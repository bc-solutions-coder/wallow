using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Services;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

internal sealed class MfaActions : IDisposable
{
    public WallowUser User { get; } = WallowUser.Create("Ada", "Example", "ada@example.test", TimeProvider.System);
    public UserManager<WallowUser> Users { get; } = Substitute.For<UserManager<WallowUser>>(
        Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);
    public DefaultHttpContext Http { get; } = new();
    public MfaPartialAuthService PartialAuth { get; }
    public MfaController Controller { get; }
    public ITimeLimitedDataProtector EnrollmentTokens { get; }

    public MfaActions(bool includeEmail = true)
    {
        ClaimsIdentity identity = new([new Claim("sub", User.Id.ToString())], "test");
        if (includeEmail)
        {
            identity.AddClaim(new Claim("email", User.Email!));
        }

        Http.User = new ClaimsPrincipal(identity);
        Http.Request.IsHttps = true;
        IHttpContextAccessor accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(Http);
        IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
        EnrollmentTokens = protection.CreateProtector("Wallow.Identity.MfaEnrollmentToken").ToTimeLimitedDataProtector();
        SignInManager<WallowUser> signIn = Substitute.For<SignInManager<WallowUser>>(
            Users, accessor, Substitute.For<IUserClaimsPrincipalFactory<WallowUser>>(), null, null, null, null);
        PartialAuth = new MfaPartialAuthService(accessor, protection, signIn, NullLogger<MfaPartialAuthService>.Instance);
        Controller = new MfaController(Substitute.For<IMfaService>(), PartialAuth, Substitute.For<IMfaLockoutService>(),
            Users, Substitute.For<IMessageBus>(), protection, NullLogger<MfaController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = Http },
        };
    }

    public void Dispose() => Users.Dispose();
}
