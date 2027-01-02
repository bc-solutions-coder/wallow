using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Frames;
using JasperFx.CodeGeneration.Model;
using JasperFx.CodeGeneration.Services;
using Wolverine.Runtime;

namespace Wallow.Api.Messaging;

/// <summary>
/// Wolverine's scope postprocessor runs before the first service lookup. Ordinary Before
/// middleware runs too late for a pooled context captured by a handler constructor.
/// </summary>
internal sealed class HandlerTenantFrame : SyncFrame, IUsesServiceProviderFrame
{
    private Variable? _context;
    private Variable? _provider;
    private Variable? _cancellation;

    public void UseServiceProvider(Variable serviceProvider) => _provider = serviceProvider;

    public override IEnumerable<Variable> FindVariables(IMethodVariables chain)
    {
        _context = chain.TryFindVariable(typeof(MessageContext), VariableSource.NotServices);
        if (_context is not null)
        {
            yield return _context;
            _cancellation = chain.TryFindVariable(typeof(CancellationToken), VariableSource.NotServices);
            if (_cancellation is not null)
            {
                yield return _cancellation;
            }
        }
    }

    public override void GenerateCode(GeneratedMethod method, ISourceWriter writer)
    {
        if (_context is not null)
        {
            string cancellation = _cancellation?.Usage ?? "default";
            writer.Write($"using var deliveryScope = (await global::Wallow.Api.Messaging.HandlerTenant.BindAsync({_provider!.Usage}, {_context.Usage}.Envelope, {cancellation}))();");
        }

        Next?.GenerateCode(method, writer);
    }
}
