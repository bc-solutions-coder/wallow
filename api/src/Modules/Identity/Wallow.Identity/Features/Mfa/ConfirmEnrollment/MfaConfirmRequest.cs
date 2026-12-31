namespace Wallow.Identity.Api.Controllers;

public sealed record MfaConfirmRequest(string Secret, string Code);
