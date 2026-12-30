using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Wallow.Architecture.Tests.Modules;

internal static class FeatureTestCoverage
{
    // Multi-operation scenarios keep their shared setup. Each entry names an executable test,
    // so moving, renaming or skipping that test breaks the association.
    private static readonly Dictionary<string, (string Path, string Method)> _sharedTests =
        new(StringComparer.Ordinal)
        {
            ["OrganizationClientBrandingController.DeleteLogo"] =
                ("Modules/Branding/Wallow.Branding.Tests/Api/OrganizationClientBrandingControllerTests.cs", "DeleteLogo_ClearsTheLogo_AndPublishes"),
            ["OrganizationClientBrandingController.GetBranding"] =
                ("Modules/Branding/Wallow.Branding.Tests/Api/OrganizationClientBrandingControllerTests.cs", "GetBranding_ForAForeignOrganization_Returns404"),
            ["OrganizationClientBrandingController.UpsertBranding"] =
                ("Modules/Branding/Wallow.Branding.Tests/Api/OrganizationClientBrandingControllerTests.cs", "UpsertBranding_ForAForeignOrganization_Returns404"),
            ["PushConfigurationController.GetWebPushKeys"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/WebPushSubscriptionTests.cs", "KeyManagement_TestAdministratorCanRotateAndIdempotentlyRetireKeys"),
            ["PushConfigurationController.RetireWebPushKey"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/WebPushSubscriptionTests.cs", "KeyManagement_TestAdministratorCanRotateAndIdempotentlyRetireKeys"),
            ["PushConfigurationController.RotateWebPushKey"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/WebPushSubscriptionTests.cs", "KeyManagement_TestAdministratorCanRotateAndIdempotentlyRetireKeys"),
            ["PushDevicesController.GetWebPushPublicKey"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/WebPushSubscriptionTests.cs", "PublicKey_OrdinaryMemberReceivesOnlyCurrentPublicMaterial"),
            ["UserNotificationSettingsController.SetNotificationTypeEnabled"] =
                ("Modules/Notifications/Wallow.Notifications.Tests/Api/UserNotificationSettingsControllerTests.cs", "SetNotificationTypeEnabled_WhenSuccess_ReturnsNoContent"),
            ["LocalStorageController.Download"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/LocalStorageControllerTests.cs", "Download_WithValidSignature_StreamsFileContent"),
            ["LocalStorageController.Upload"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/LocalStorageControllerTests.cs", "Upload_WithValidSignature_WritesRequestBodyToStorage"),
            ["StorageController.Download"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageControllerTests.cs", "Download_WhenFound_ReturnsRedirect"),
            ["StorageSettingsController.DeleteTenantSetting"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "DeleteTenantSetting_WithCodeDefinedKey_ReturnsNoContent"),
            ["StorageSettingsController.DeleteUserSetting"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "DeleteUserSetting_WithCodeDefinedKey_ReturnsNoContent"),
            ["StorageSettingsController.GetConfig"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "GetConfig_WhenUserExists_ReturnsOkWithConfig"),
            ["StorageSettingsController.GetTenantSettings"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "GetTenantSettings_WhenNoOverrides_ReturnsEmptyList"),
            ["StorageSettingsController.GetUserSettings"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "GetUserSettings_WhenNoOverrides_ReturnsEmptyList"),
            ["StorageSettingsController.UpsertTenantSetting"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "UpsertTenantSetting_WithCodeDefinedKey_ReturnsNoContent"),
            ["StorageSettingsController.UpsertUserSetting"] =
                ("Modules/Storage/Wallow.Storage.Tests/Api/Controllers/StorageSettingsControllerTests.cs", "UpsertUserSetting_WithCodeDefinedKey_ReturnsNoContent"),
            ["OrganizationsController.Archive"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/Organizations/OrganizationArchiveRevocationTests.cs", "Archive_RevokesBoundClientAndMemberTokens_AndReactivateRestoresAccess"),
            ["OrganizationsController.Delete"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/Organizations/OrganizationDeletionTests.cs", "Delete_EndsEveryCredential_RemovesEveryRow_AndLeavesMembersTheirAccounts"),
            ["OrganizationsController.LiftPlatformSuspension"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/Organizations/OrganizationPlatformSuspensionTests.cs", "PlatformSuspension_KillsEveryTokenAndFreezesTheOrganization_UntilLifted"),
            ["OrganizationsController.PlacePlatformSuspension"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/Organizations/OrganizationPlatformSuspensionTests.cs", "PlatformSuspension_RequiresAGlobalAdmin_AReason_AndRefusesARepeat"),
            ["OrganizationsController.Reactivate"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/Organizations/OrganizationArchiveRevocationTests.cs", "Reactivate_RestoresOnlyClientsTheOrganizationDidNotSuspendItself"),
            ["OrganizationClientsController.Delete"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientLifecycleTests.cs", "Delete_EndsEveryCredential_RemovesBranding_AndAFreshRegistrationStartsClean"),
            ["OrganizationClientsController.Suspend"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientLifecycleTests.cs", "Suspend_EndsEveryCredential_AndReinstate_RestoresLoginWithoutAskingConsentAgain"),
            ["OrganizationClientsController.Reinstate"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientLifecycleTests.cs", "Suspend_EndsEveryCredential_AndReinstate_RestoresLoginWithoutAskingConsentAgain"),
            ["OrganizationClientsController.Register"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ApplicationRegistrationTests.cs", "Register_RefusesAnIncompleteOrUnsafeRequest"),
            ["OrganizationClientsController.RotateSecret"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientSecretRotationTests.cs", "Rotate_RevealsANewSecretOnce_AndTheOldOneStopsWorkingImmediately"),
            ["OrganizationClientsController.GetById"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ApplicationRegistrationTests.cs", "Ledger_ListsGetsPatchesAndDeletes_WithoutEverRevealingTheSecretAgain"),
            ["OrganizationClientsController.List"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ApplicationRegistrationTests.cs", "Ledger_ListsGetsPatchesAndDeletes_WithoutEverRevealingTheSecretAgain"),
            ["OrganizationClientsController.Update"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ApplicationRegistrationTests.cs", "Ledger_ListsGetsPatchesAndDeletes_WithoutEverRevealingTheSecretAgain"),
            ["OrganizationClientsController.PlacePlatformSuspension"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientPlatformSuspensionTests.cs", "PlatformSuspension_RequiresAGlobalAdmin_AReason_AndRefusesARepeat"),
            ["OrganizationClientsController.LiftPlatformSuspension"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/ClientPlatformSuspensionTests.cs", "PlatformSuspension_RefusesTheClientEverywhere_AndTheOrganizationCannotLiftIt"),
            ["OrganizationClientsController.EnableObservability"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryLifecycleTests.cs", "RevokeWithoutGateway_RemainsPending_AndDeletionRetainsTombstone"),
            ["OrganizationClientsController.RevokeObservability"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryLifecycleTests.cs", "RevokeWithoutGateway_RemainsPending_AndDeletionRetainsTombstone"),
            ["OrganizationClientsController.RotateObservability"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryLifecycleTests.cs", "Lifecycle_RefusesMembersAndOtherOrganizations"),
            ["OrganizationClientsController.DisableObservability"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryLifecycleTests.cs", "Lifecycle_RefusesMembersAndOtherOrganizations"),
            ["MeAuthorizationsController.ListConnectedApplications"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/ConnectedApplicationTests.cs", "List_NamesTheConsentedApplicationWithItsScopes"),
            ["MeAuthorizationsController.WithdrawConsent"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/ConnectedApplicationTests.cs", "Withdraw_KillsRefreshAndBearerAccess_AndEmptiesTheList"),
            ["AuthorizeContextController.Get"] =
                ("Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/AuthorizeContextTests.cs", "BoundClient_DescribesClientOrganizationAndScopes"),
        };

    public static bool HasTest(string module, string feature, string action)
    {
        string tests = Path.Combine(FeatureStructureTests.ModulesDirectory(), "..", "..", "tests");
        if (_sharedTests.TryGetValue(action, out (string Path, string Method) shared))
        {
            return ContainsTest(File.ReadAllText(Path.Combine(tests, shared.Path)), shared.Method);
        }

        string mirror = Path.Combine(tests, "Modules", module, $"Wallow.{module}.Tests", "Features", feature);
        return Directory.Exists(mirror) && Directory.EnumerateFiles(mirror, "*.cs")
            .Any(path => ContainsTest(File.ReadAllText(path), null));
    }

    internal static bool ContainsTest(string source, string? methodName) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => methodName is null || method.Identifier.ValueText == methodName)
            .Any(method => method.AttributeLists.SelectMany(list => list.Attributes)
                .Any(attribute => attribute.Name.ToString() is "Fact" or "Theory" &&
                    attribute.ArgumentList?.Arguments.Any(argument => argument.NameEquals?.Name.Identifier.ValueText == "Skip") != true)
                && method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any());
}
