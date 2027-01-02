using Microsoft.EntityFrameworkCore;
using Wallow.Shared.Kernel.Persistence;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

public sealed class ReadDbContext<TContext> : IReadDbContext<TContext>, IDisposable, IAsyncDisposable where TContext : DbContext
{
    public ReadDbContext(TContext context, bool blockWrites = false)
    {
        Context = context;
        Context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

        if (blockWrites)
        {
            Context.SavingChanges += OnSavingChanges;
        }
    }

    public TContext Context { get; }

    public void Dispose() => Context.Dispose();

    public ValueTask DisposeAsync() => Context.DisposeAsync();

    private static void OnSavingChanges(object? sender, SavingChangesEventArgs e)
    {
        throw new InvalidOperationException("Read context does not allow writes.");
    }
}
