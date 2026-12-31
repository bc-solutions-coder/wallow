using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Domain.Entities;

namespace Wallow.Inquiries.Application.Queries;

internal static class InquirySummaryProjection
{
    internal static async Task<InquiryWindow> ReadAsync(
        IQueryable<Inquiry> rows,
        InquiryPageRequest page,
        CancellationToken ct)
    {
        if (page.Status is { } status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        if (page.After is { } after)
        {
            // Compare the same pair used by ORDER BY, including the mapped UUID.
            rows = rows.Where(row => EF.Functions.LessThan(
                ValueTuple.Create(row.CreatedAt, row.Id),
                ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        List<InquirySummary> items = await rows.AsNoTracking()
            .OrderByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Take(page.Limit + 1)
            .Select(row => new InquirySummary(
                row.Id.Value, row.Name, row.Company, row.Status.ToString(), row.CreatedAt))
            .ToListAsync(ct);

        bool hasMore = items.Count > page.Limit;
        if (hasMore)
        {
            items.RemoveAt(page.Limit);
        }

        return new InquiryWindow(items, hasMore);
    }
}
