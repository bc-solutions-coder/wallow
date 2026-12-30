using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wallow.Identity.Infrastructure.Extensions;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Infrastructure.Modules;

namespace Wallow.Identity.Infrastructure.Modules;

/// <summary>
/// Core Identity module, including API key authentication and the OpenIddict adapters.
/// </summary>
public sealed class IdentityModule : IWallowModule
{
    /// <summary>
    /// Schema shared by the model and migration history table.
    /// The seeder accesses this internal constant through its InternalsVisibleTo grant.
    /// </summary>
    internal const string Schema = "identity";

    public string Name => "Identity";

    public bool IsCore => true;

    public IReadOnlyList<Assembly> HandlerAssemblies =>
    [
        typeof(IdentityModule).Assembly,
    ];

    public IReadOnlyList<Type> DbContextTypes => [typeof(IdentityDbContext)];

    public string SchemaName => Schema;

    public IServiceCollection AddServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        return services.AddIdentityModule(configuration, environment);
    }
}
