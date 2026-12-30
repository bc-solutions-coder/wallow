namespace Wallow.Identity.Api.Contracts.Requests;

public sealed record SendMagicLinkRequest(string Email, string? ReturnUrl = null, string? ClientId = null);
