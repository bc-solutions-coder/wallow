using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Api.Tests.Integration.Inquiries;

public sealed partial class InquiryHttpTests
{
    private const string Summaries = Root + "/summaries";
    private const string SubmittedSummaries = Root + "/submitted/summaries";

    [Fact]
    [Trait("Category", "CrossTenant")]
    public async Task SummaryPages_SeekByTimestampAndIdOnPostgres_AndRecheckTheCaller()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid user = Guid.NewGuid();
        SummaryReads reads = new();
        await using WebApplicationFactory<Program> replica = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<InquiriesDbContext>(
                options => options.AddInterceptors(reads), ServiceLifetime.Singleton)));
        using HttpClient staff = Client(tenant, user, "admin");

        using HttpClient owner = Client(tenant, user, "user");
        using HttpClient changedUser = Client(tenant, Guid.NewGuid(), "admin");
        using HttpClient foreign = Client(Guid.NewGuid(), user, "admin");

        Guid[] ids = new Guid[6];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = await SubmitAsync(staff, user, ct);
        }

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            InquiriesDbContext db = scope.ServiceProvider.GetRequiredService<InquiriesDbContext>();
            // Include a tie spanning multiple pages at PostgreSQL's timestamp precision.
            int count = await db.Database.ExecuteSqlAsync(
                $"UPDATE inquiries.inquiries SET created_at = '2025-01-01T12:30:00.123456Z' WHERE tenant_id = {tenant}", ct);
            count.Should().Be(ids.Length);
        }

        InquirySummaryPage first = (await staff.GetFromJsonAsync<InquirySummaryPage>($"{Summaries}?limit=2", ct))!;
        first.Items.Should().HaveCount(2);
        first.NextCursor.Should().NotBeNullOrEmpty();
        string token = first.NextCursor!;
        string continuation = $"{Summaries}?limit=2&cursor={token}";
        (await owner.GetAsync(continuation, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await changedUser.GetAsync(continuation, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await foreign.GetAsync(continuation, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staff.GetAsync($"{SubmittedSummaries}?cursor={token}", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staff.GetAsync($"{continuation}&status=New", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Rotate on this fixture’s isolated key ring before the other replica starts.
        // A new default key must not invalidate unexpired continuations.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        IKeyManager keys = factory.Services.GetRequiredService<IKeyManager>();
        keys.CreateNewKey(now, now.AddDays(90));
        using HttpClient next = Client(tenant, user, "admin", replica);

        // A new row ahead of the cursor must neither shift the next page nor appear twice.
        await SubmitAsync(staff, user, ct);
        List<Guid> seen = [.. first.Items.Select(item => item.Id)];
        for (int page = 2; page <= 3; page++)
        {
            InquirySummaryPage result = (await next.GetFromJsonAsync<InquirySummaryPage>(continuation, ct))!;
            result.Items.Should().HaveCount(2);
            seen.AddRange(result.Items.Select(item => item.Id));
            if (page == 2)
            {
                result.NextCursor.Should().NotBeNullOrEmpty();
                continuation = $"{Summaries}?limit=2&cursor={result.NextCursor}";
            }
            else
            {
                result.NextCursor.Should().BeNull();
            }
        }

        seen.Should().Equal(ids.OrderDescending());
        await AssertInvalidContinuationsAsync(staff, tenant, user, token, ct);
        reads.Queries.Should().HaveCount(2);
        foreach ((string sql, int take) in reads.Queries)
        {
            sql.Should().Contain("tenant_id").And.Contain("created_at").And.Contain(") < (")
                .And.Contain("ORDER BY").And.Contain("LIMIT").And.NotContain("OFFSET")
                .And.NotContain("message").And.NotContain("email").And.NotContain("phone")
                .And.NotContain("submitter_ip_address");
            take.Should().Be(3);
        }

        (await foreign.GetFromJsonAsync<InquirySummaryPage>(Summaries, ct))!.Items.Should().BeEmpty();
        (await changedUser.GetFromJsonAsync<InquirySummaryPage>(SubmittedSummaries, ct))!.Items.Should().BeEmpty();
        InquirySummaryPage mine = (await owner.GetFromJsonAsync<InquirySummaryPage>(
            $"{SubmittedSummaries}?limit=1&status=new", ct))!;
        mine.Items.Should().ContainSingle();
        mine.NextCursor.Should().NotBeNullOrEmpty();
        using HttpResponseMessage update = await staff.PatchAsJsonAsync(
            $"{Root}/{seen[^1]}/status", new UpdateInquiryStatusRequest("Reviewed"), ct);
        update.EnsureSuccessStatusCode();
        InquirySummaryPage rest = (await owner.GetFromJsonAsync<InquirySummaryPage>(
            $"{SubmittedSummaries}?cursor={mine.NextCursor}&status=New", ct))!;
        rest.Items.Should().HaveCount(5).And.OnlyContain(item => item.Status == "New");
        rest.NextCursor.Should().BeNull();

        JsonElement body = await staff.GetFromJsonAsync<JsonElement>($"{Summaries}?limit=1", ct);
        body.GetProperty("items")[0].EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["id", "name", "company", "status", "createdAt"]);
        (await staff.GetFromJsonAsync<InquiryResponse[]>(Root, ct))!.Should().HaveCount(7);
        (await owner.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct))!.Should().HaveCount(7);
    }

    private async Task AssertInvalidContinuationsAsync(HttpClient staff, Guid tenant, Guid user, string cursor, CancellationToken ct)
    {
        ITimeLimitedDataProtector protector = factory.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Wallow.Inquiries.Cursor.v1", "summaries", tenant.ToString("D"),
                $"user={user}", "client=", "status=")
            .ToTimeLimitedDataProtector();
        byte[] token = WebEncoders.Base64UrlDecode(cursor);
        byte[] payload = protector.Unprotect(token, out DateTimeOffset expiry);
        expiry.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(2));
        byte[] expired = protector.Protect(payload, DateTimeOffset.UtcNow.AddSeconds(-5));
        token[^1] ^= 1;
        foreach (byte[] invalid in new[] { expired, token })
        {
            using HttpResponseMessage response = await staff.GetAsync(
                $"{Summaries}?cursor={WebEncoders.Base64UrlEncode(invalid)}", ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?cursor=bogus")]
    [InlineData("?cursor=")]
    [InlineData("?status=invalid")]
    public async Task SummaryPages_RejectInvalidRequests(string query)
    {
        using HttpClient staff = Client(Guid.NewGuid(), Guid.NewGuid(), "admin");
        foreach (string path in new[] { Summaries, SubmittedSummaries })
        {
            using HttpResponseMessage result = await staff.GetAsync(path + query, TestContext.Current.CancellationToken);
            result.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    private sealed class SummaryReads : DbCommandInterceptor
    {
        internal ConcurrentQueue<(string Sql, int Take)> Queries { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM inquiries.inquiries", StringComparison.Ordinal))
            {
                int take = command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value)
                    .OfType<int>().SingleOrDefault();
                Queries.Enqueue((command.CommandText, take));
            }

            return ValueTask.FromResult(result);
        }
    }
}
