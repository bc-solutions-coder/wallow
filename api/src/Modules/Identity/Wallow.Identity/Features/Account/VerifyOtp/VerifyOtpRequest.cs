namespace Wallow.Identity.Api.Contracts.Requests;

public sealed record VerifyOtpRequest(string Email, string Code, bool RememberMe = false);
