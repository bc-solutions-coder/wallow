using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Wallow.Architecture.Tests.Modules;

public sealed class IdentityAdapterTests
{
    private const string DevelopmentRoute = "v{version:apiVersion}/identity/test/isolated-org";

    // OpenIddict owns these request/response exchanges. Userinfo serves two verbs.
    private static readonly Dictionary<string, (string Template, string Verbs)> _adapters =
        new(StringComparer.Ordinal)
        {
            ["AuthorizationController.Authorize"] = ("connect/authorize", "GET"),
            ["AuthorizationController.AuthorizePost"] = ("connect/authorize", "POST"),
            ["LogoutController.Logout"] = ("connect/logout", "GET"),
            ["LogoutController.LogoutPost"] = ("connect/logout", "POST"),
            ["TokenController.Exchange"] = ("connect/token", "POST"),
            ["UserinfoController.Userinfo"] = ("connect/userinfo", "GET,POST"),
            ["TestSupportController.CreateIsolatedOrg"] = (DevelopmentRoute, "POST"),
        };

    internal static bool IsOrdinary(Type controller, MethodInfo action) =>
        !_adapters.ContainsKey($"{controller.Name}.{action.Name}") &&
        !LegacyIdentityActions.Remaining.Contains($"{controller.Name}.{action.Name}");

    [Fact]
    public void OnlyTheNamedProtocolAndDevelopmentMethodsKeepAdapterRoutes()
    {
        Type[] controllers = ModuleLayout.Load("Identity", "Api").GetTypes()
            .Where(type => type.IsSubclassOf(typeof(ControllerBase))).ToArray();
        foreach ((string name, (string template, string verbs)) in _adapters)
        {
            string[] parts = name.Split('.');
            Type controller = controllers.Single(type => type.Name == parts[0]);
            MethodInfo method = controller.GetMethod(parts[1])!;
            HttpMethodAttribute[] routes = method.GetCustomAttributes<HttpMethodAttribute>().ToArray();
            string prefix = controller.GetCustomAttribute<RouteAttribute>()!.Template.TrimStart('~', '/');
            routes.Select(route => (prefix + "/" + route.Template).TrimEnd('/')).Should().OnlyContain(value => value == template);
            routes.SelectMany(route => route.HttpMethods).Should().BeEquivalentTo(verbs.Split(','));
            if (template == DevelopmentRoute)
            {
                controller.IsDefined(typeof(AuthorizeAttribute)).Should().BeTrue();
                controller.GetCustomAttribute<ApiExplorerSettingsAttribute>()!.IgnoreApi.Should().BeTrue();
                method.IsDefined(typeof(AllowAnonymousAttribute)).Should().BeFalse();
            }
            else
            {
                controller.IsDefined(typeof(AllowAnonymousAttribute)).Should().BeTrue();
            }
        }
    }

    [Fact]
    public void AnAdditionalActionOnAnAdapterStillNeedsAFeature()
    {
        Type controller = ModuleLayout.Load("Identity", "Api").GetTypes().Single(type => type.Name == "TokenController");
        IsOrdinary(controller, typeof(object).GetMethod(nameof(ToString), Type.EmptyTypes)!).Should().BeTrue();
    }
}
