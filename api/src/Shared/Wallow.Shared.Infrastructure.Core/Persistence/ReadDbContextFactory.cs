using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

public sealed class ReadDbContextFactory<TContext> where TContext : DbContext
{
    private readonly DbContextOptions<TContext> _options;

    public ReadDbContextFactory(string connectionString)
    {
        DbContextOptionsBuilder<TContext> builder = new();
        builder.UseNpgsql(connectionString);
        _options = builder.Options;
    }

    public ReadDbContext<TContext> CreateReadDbContext(IServiceProvider? provider = null)
    {
        TContext context = provider is null
            ? (TContext)Activator.CreateInstance(typeof(TContext), _options)!
            : ActivatorUtilities.CreateInstance<TContext>(provider, _options);
        if (provider is not null && context is ITenantCheckout checkout)
        {
            try
            {
                checkout.Bind(provider);
            }
            catch
            {
                context.Dispose();
                throw;
            }
        }

        return new ReadDbContext<TContext>(context, blockWrites: true);
    }
}
