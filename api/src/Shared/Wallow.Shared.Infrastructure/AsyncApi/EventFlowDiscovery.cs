using System.Reflection;
using Wallow.Shared.Contracts;
using Wolverine;
using Wolverine.Attributes;

namespace Wallow.Shared.Infrastructure.AsyncApi;

public sealed record EventFlowInfo(
    Type EventType,
    string EventTypeName,
    string SourceModule,
    string ExchangeName,
    IReadOnlyList<ConsumerInfo> Consumers,
    bool SagaTrigger)
{
    public IReadOnlyList<string> ConsumerModules =>
        Consumers.Select(c => c.Module).Distinct().ToList();
}

public sealed record ConsumerInfo(
    string Module,
    string HandlerTypeName,
    string HandlerMethodName,
    bool IsSaga);

public sealed class EventFlowDiscovery
{
    private const string ContractsNamespacePrefix = "Wallow.Shared.Contracts.";
    private const string ModuleNamespacePrefix = "Wallow.";

    public IReadOnlyList<EventFlowInfo> Discover(IEnumerable<Assembly> assemblies)
    {
        Assembly[] sources = assemblies.Distinct().ToArray();
        return Discover(sources, sources);
    }

    public IReadOnlyList<EventFlowInfo> Discover(
        IEnumerable<Assembly> contractAssemblies,
        IEnumerable<Assembly> handlerAssemblies)
    {
        Dictionary<Type, List<ConsumerInfo>> consumers = contractAssemblies.Distinct()
            .SelectMany(SafeGetTypes)
            .Where(type => typeof(IIntegrationEvent).IsAssignableFrom(type) && !type.IsAbstract && !type.IsInterface)
            .Distinct()
            .ToDictionary(type => type, _ => new List<ConsumerInfo>());

        const BindingFlags methods = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (Type type in handlerAssemblies.Distinct().SelectMany(SafeGetTypes).Where(type => type.IsClass).Distinct())
        {
            bool saga = IsSagaType(type);
            if (type.IsDefined(typeof(WolverineIgnoreAttribute)) || (!saga && !IsHandlerType(type)))
            {
                continue;
            }

            foreach (MethodInfo method in type.GetMethods(methods))
            {
                bool startsSaga = saga && method.IsStatic && method.Name == "Start";
                if ((!startsSaga && method.Name is not ("Handle" or "HandleAsync")) ||
                    method.IsDefined(typeof(WolverineIgnoreAttribute)))
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (method.IsAbstract || parameters.Length == 0 ||
                    !consumers.TryGetValue(parameters[0].ParameterType, out List<ConsumerInfo>? handlers))
                {
                    continue;
                }

                handlers.Add(new ConsumerInfo(ExtractModuleFromHandlerNamespace(type), type.Name, method.Name, saga));
            }
        }

        return consumers.Select(pair => new EventFlowInfo(
                pair.Key, pair.Key.Name, ExtractModuleFromContractsNamespace(pair.Key),
                pair.Key.FullName ?? pair.Key.Name, pair.Value,
                pair.Value.Any(consumer => consumer.IsSaga && consumer.HandlerMethodName == "Start")))
            .OrderBy(flow => flow.SourceModule).ThenBy(flow => flow.EventTypeName).ToList();
    }

    private static string ExtractModuleFromContractsNamespace(Type type)
    {
        string? ns = type.Namespace;
        if (ns is null || !ns.StartsWith(ContractsNamespacePrefix, StringComparison.Ordinal))
        {
            return "Unknown";
        }

        string remainder = ns[ContractsNamespacePrefix.Length..];
        int dotIndex = remainder.IndexOf('.', StringComparison.Ordinal);
        return dotIndex > 0 ? remainder[..dotIndex] : remainder;
    }

    private static string ExtractModuleFromHandlerNamespace(Type type)
    {
        string? ns = type.Namespace;
        if (ns is null || !ns.StartsWith(ModuleNamespacePrefix, StringComparison.Ordinal))
        {
            return "Unknown";
        }

        string remainder = ns[ModuleNamespacePrefix.Length..];

        if (remainder.StartsWith("Shared.", StringComparison.Ordinal))
        {
            return "Shared";
        }

        int dotIndex = remainder.IndexOf('.', StringComparison.Ordinal);
        return dotIndex > 0 ? remainder[..dotIndex] : remainder;
    }

    // Wolverine matches the singular suffix. A plural class such as AuthAuditEventHandlers
    // needs an explicit marker. Merely having a public Handle method does not register it.
    private static bool IsHandlerType(Type type) =>
        type.Name.EndsWith("Handler", StringComparison.Ordinal) ||
        type.Name.EndsWith("Consumer", StringComparison.Ordinal) ||
        type.IsDefined(typeof(WolverineHandlerAttribute)) ||
        typeof(IWolverineHandler).IsAssignableFrom(type);

    private static bool IsSagaType(Type type) =>
        !type.IsAbstract && type.IsClass &&
        GetBaseTypes(type).Any(bt => bt.Name == "Saga");

    private static IEnumerable<Type> GetBaseTypes(Type type)
    {
        Type? current = type.BaseType;
        while (current is not null)
        {
            yield return current;
            current = current.BaseType;
        }
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return ex.Types.OfType<Type>(); }
    }
}
