using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace Wallow.Architecture.Tests.Modules.Fixtures.Domain.Policies.Grant;

internal sealed record DatabaseDecision(DbContext Context);
internal sealed record HttpDecision(HttpContext Context);
internal sealed record HttpClientDecision(HttpClient Client);
internal sealed record MessageDecision(IMessageBus Bus);
internal sealed record ValidDecision(bool Granted);

internal static class DatabaseRead
{
    public static async Task<List<string>> Read(IQueryable<string> query, CancellationToken ct) =>
        await query.ToListAsync(ct);
}
