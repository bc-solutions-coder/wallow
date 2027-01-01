using Microsoft.EntityFrameworkCore;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>Visit each due tenant once before refilling. A perpetually overdue or broken
/// tenant cannot pin the first page. Never cache a context, message or authorization.</summary>
internal sealed class TenantRotation
{
    private readonly Lock _gate = new();
    private readonly Queue<TenantId> _waiting = new();

    internal async Task<TenantId[]> NextAsync(IQueryable<TenantId> due, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_waiting.Count > 0)
            {
                return TakeBatch();
            }
        }

        TenantId[] snapshot = await due.ToArrayAsync(ct);
        lock (_gate)
        {
            if (_waiting.Count == 0)
            {
                foreach (TenantId tenant in snapshot)
                {
                    _waiting.Enqueue(tenant);
                }
            }
            return TakeBatch();
        }
    }

    private TenantId[] TakeBatch()
    {
        TenantId[] result = new TenantId[Math.Min(10, _waiting.Count)];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = _waiting.Dequeue();
        }
        return result;
    }
}
