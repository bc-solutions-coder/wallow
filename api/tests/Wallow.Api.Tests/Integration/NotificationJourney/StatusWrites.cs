using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

internal static class StatusWrites
{
    public static Task RequireDurableConsumersAsync(InquiriesDbContext db, CancellationToken ct) =>
        // Observe the transaction at COMMIT, before the in-memory flush. A buffered queue
        // or a separate transaction cannot satisfy this deferred database assertion.
        db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION inquiries.verify_status_outbox() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE
                recipient_domain bytea;
            BEGIN
                SELECT convert_to('@' || split_part(email, '@', 2), 'UTF8') INTO STRICT recipient_domain
                FROM inquiries.inquiries WHERE id = NEW.inquiry_id;
                IF (SELECT count(*) = 2 AND count(DISTINCT received_at) = 2
                    FROM wolverine.wolverine_incoming_envelopes
                    WHERE message_type = 'Wallow.Shared.Contracts.Inquiries.Events.InquiryStatusChangedEvent'
                      AND position(convert_to('application/vnd.wallow.protected-json', 'UTF8') in body) > 0
                      AND position(recipient_domain in body) = 0
                      AND xmin::text::bigint = txid_current()) IS NOT TRUE THEN
                    RAISE EXCEPTION 'Expected both status consumers in the producer transaction';
                END IF;
                RETURN NEW;
            END $$;
            CREATE CONSTRAINT TRIGGER verify_status_outbox AFTER INSERT ON inquiries.status_transitions
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION inquiries.verify_status_outbox();
            """, ct);

    public static async Task RollBackAtCommitAsync(InquiriesDbContext db, HttpClient writer, InquiryId id, CancellationToken ct)
    {
        // Fail after SaveChanges and outbox enrollment, when the transaction attempts to commit.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION inquiries.reject_commit() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'rollback fixture'; END $$;
            CREATE CONSTRAINT TRIGGER reject_commit AFTER INSERT ON inquiries.status_transitions
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION inquiries.reject_commit();
            """, ct);
        try
        {
            await NotificationJourneyTests.PatchAsync(writer, id, "Contacted", HttpStatusCode.InternalServerError, ct);
            (await db.Inquiries.SingleAsync(i => i.Id == id, ct)).Status.Should().Be(InquiryStatus.Reviewed);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP FUNCTION inquiries.reject_commit() CASCADE", ct);
        }
    }

    public static async Task RetryAtCommitAsync(InquiriesDbContext db, HttpClient writer, InquiryId id, CancellationToken ct)
    {
        // Sequence increments survive rollback, so only the first COMMIT is rejected.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE SEQUENCE inquiries.commit_attempt;
            CREATE FUNCTION inquiries.retry_once() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF nextval('inquiries.commit_attempt') = 1 THEN
                    RAISE EXCEPTION 'retry fixture' USING ERRCODE = '40001';
                END IF;
                RETURN NEW;
            END $$;
            CREATE CONSTRAINT TRIGGER retry_once AFTER INSERT ON inquiries.status_transitions
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION inquiries.retry_once();
            """, ct);
        try
        {
            await NotificationJourneyTests.PatchAsync(writer, id, "Contacted", HttpStatusCode.OK, ct);
            long attempts = await db.Database.SqlQueryRaw<long>(
                """SELECT last_value AS "Value" FROM inquiries.commit_attempt""").SingleAsync(ct);
            attempts.Should().Be(2);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync(
                "DROP FUNCTION inquiries.retry_once() CASCADE; DROP SEQUENCE inquiries.commit_attempt", ct);
        }
    }

    public static async Task CompeteAsync(InquiriesDbContext db, HttpClient writer, InquiryId id, CancellationToken ct)
    {
        // Readers can both load New. Release the lock only after both guarded readers are waiting.
        await using NpgsqlConnection gate = new(db.Database.GetConnectionString());
        await gate.OpenAsync(ct);
        await using NpgsqlTransaction transaction = await gate.BeginTransactionAsync(ct);
        await using NpgsqlCommand hold = new("SELECT id FROM inquiries.inquiries WHERE id = $1 FOR UPDATE", gate, transaction);
        hold.Parameters.AddWithValue(id.Value);
        (await hold.ExecuteScalarAsync(ct)).Should().Be(id.Value);
        await using NpgsqlConnection observer = new(db.Database.GetConnectionString());
        await observer.OpenAsync(ct);
        string path = $"/v1/inquiries/{id.Value}/status";
        Task<HttpResponseMessage> first = writer.PatchAsJsonAsync(path, new { newStatus = "Reviewed" }, ct);
        Task<HttpResponseMessage> second = writer.PatchAsJsonAsync(path, new { newStatus = "Reviewed" }, ct);
        await NotificationJourneyTests.UntilAsync(async () =>
        {
            await using NpgsqlCommand waiting = new("""
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                AND query ILIKE '%inquiries%FOR UPDATE%'
                """, observer);
            return (long)(await waiting.ExecuteScalarAsync(ct))! == 2;
        }, "both writers did not reach the guarded update", ct);
        await transaction.CommitAsync(ct);
        using HttpResponseMessage a = await first;
        using HttpResponseMessage b = await second;
        new[] { a.StatusCode, b.StatusCode }.Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await db.Inquiries.SingleAsync(i => i.Id == id, ct)).Status.Should().Be(InquiryStatus.Reviewed);
    }
}
