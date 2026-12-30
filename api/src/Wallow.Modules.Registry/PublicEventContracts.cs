using System.Reflection;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Modules.Registry;

/// <summary>Declaration sources for tooling. Handler discovery belongs to enabled modules.</summary>
public static class PublicEventContracts
{
    public static IReadOnlyList<Assembly> Assemblies { get; } =
    [
        typeof(IIntegrationEvent).Assembly,
        typeof(InquirySubmittedEvent).Assembly
    ];
}
