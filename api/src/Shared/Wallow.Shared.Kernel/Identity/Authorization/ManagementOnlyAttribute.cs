namespace Wallow.Shared.Kernel.Identity.Authorization;

/// <summary>Requires a management client session without business data authority.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class ManagementOnlyAttribute : Attribute;
