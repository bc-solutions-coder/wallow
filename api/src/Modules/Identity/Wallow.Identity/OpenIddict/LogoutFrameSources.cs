namespace Wallow.Identity.Api.Controllers;

/// <summary>Registered notification targets for the session being signed out.</summary>
public sealed record LogoutFrameSources(IReadOnlyList<Uri> Destinations);
