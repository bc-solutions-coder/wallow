using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;
using Wolverine.Runtime;

namespace Wallow.Api.Messaging;

public static class HandlerTenant
{
    internal static void Configure(WolverineOptions options)
    {
        options.ScopingFrameSources.Add(static () => new HandlerTenantFrame());
        options.Policies.AddMiddleware(typeof(HandlerTenant));
        options.MetadataRules.Add(new DeliveryMetadataRule());
    }

    // Include the already service-located ITenantContext in every chain. This forces
    // a scope even for static handlers that currently have no scoped dependencies.
    public static Task BeforeAsync(Envelope envelope, ITenantContext tenant)
    {
        DeliveryContract contract = DeliveryContract.For(envelope.Message!);
        if ((contract.Kind == DeliveryKind.Inline || contract is { Kind: DeliveryKind.Business, State: null })
            && (!tenant.IsResolved || tenant.IsMaintenance || tenant.IsManagement))
        {
            throw new UnauthorizedAccessException("Handler scope was not verified.");
        }

        if (contract.Kind == DeliveryKind.Inline)
        {
            // InvokeAsync does not go through the outgoing metadata rules. Preserve the
            // approved request owner for any child messages this command may publish.
            DeliveryMetadataRule.Address(envelope, tenant.TenantId.Value, tenant.ProductId);
        }

        return Task.CompletedTask;
    }

    // Verify first. The generated handler opens the returned scope on its execution context.
    public static ValueTask<Func<IDisposable>> BindAsync(IServiceProvider services, Envelope envelope, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        object message = envelope.Message ?? throw new UnauthorizedAccessException("Missing message.");
        DeliveryContract contract = DeliveryContract.For(message);
        if (contract.Kind == DeliveryKind.Other)
        {
            // Wolverine infrastructure uses the same generator. It has no business authority.
            if (message.GetType().Assembly == typeof(WallowModules).Assembly
                || message.GetType().Assembly.GetName().Name is "Wallow.Identity" or "Wallow.Notifications" or "Wallow.Inquiries" or "Wallow.Storage" or "Wallow.Branding")
            {
                throw new UnauthorizedAccessException("Unknown application message.");
            }

            return ValueTask.FromResult<Func<IDisposable>>(static () => EmptyScope.Instance);
        }

        DeliveryOwner owner = Validate(envelope, contract, services.GetRequiredService<IWolverineRuntime>().Options.ServiceName);
        IWorkerTenantScope worker = services.GetRequiredService<IWorkerTenantScope>();
        switch (contract.Kind)
        {
            case DeliveryKind.Setup:
            case DeliveryKind.Management:
                return ValueTask.FromResult<Func<IDisposable>>(() => worker.BeginManagement(message.GetType().Name));
            case DeliveryKind.Inline:
                HttpContext? http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
                ITenantContext? caller = http?.RequestServices.GetRequiredService<ITenantContext>();
                if (caller is not { IsResolved: true, IsManagement: false, IsMaintenance: false }
                    || (owner.TenantId.HasValue && caller.TenantId.Value != owner.TenantId)
                    || (owner.ProductId.HasValue && caller.ProductId != owner.ProductId))
                {
                    throw new UnauthorizedAccessException("An inline operation requires its verified request.");
                }

                return ValueTask.FromResult<Func<IDisposable>>(() => worker.BindInline(caller));
            default:
                Guid tenantId = owner.TenantId ?? throw new UnauthorizedAccessException("Missing delivery tenant.");
                return contract.State is { } state
                    ? worker.BindLifecycleAsync(tenantId, state, cancellation)
                    : worker.BindAsync(tenantId, owner.ProductId, cancellation);
        }
    }

    internal static DeliveryOwner Validate(Envelope envelope, DeliveryContract contract, string serviceName)
    {
        bool inline = contract.Kind is DeliveryKind.Inline or DeliveryKind.Setup or DeliveryKind.Settings;
        if (!string.Equals(envelope.Source, serviceName, StringComparison.Ordinal)
            || (inline ? envelope.Destination is not null : envelope.Destination?.Scheme != "local"))
        {
            throw new UnauthorizedAccessException("Untrusted message source or destination.");
        }

        DeliveryOwner owner = DeliveryOwner.Read(envelope, contract.TenantId);
        if ((contract.Kind is DeliveryKind.Setup or DeliveryKind.Management && owner.TenantId is not null)
            || (contract.Kind == DeliveryKind.Business && owner.TenantId is null)
            || ((contract.State is not null || contract.Kind == DeliveryKind.Settings) && owner.ProductId is not null))
        {
            throw new UnauthorizedAccessException("Unexpected delivery owner.");
        }

        return owner;
    }

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();
        public void Dispose() { }
    }
}
