"""Offline behavior tests for the navigation CLI and its first-run installer."""

import os
import runpy
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1]


class NavigationTests(unittest.TestCase):
    def lookup(self, *args, success=True):
        result = subprocess.run(
            [sys.executable, SCRIPTS / "wallow-navigate.py", *args],
            cwd=SCRIPTS,
            capture_output=True,
            check=False,
            text=True,
        )
        self.assertEqual(result.returncode == 0, success, result.stderr)
        return result.stdout + result.stderr

    def test_openapi_inventory(self):
        self.assertIn("OpenAPI operations match", self.lookup("check"))

    def test_component_finds_both_mutation_and_query(self):
        result = self.lookup(
            "http", "apps/wallow-auth/src/features/login/components/MagicLinkLoginForm.tsx"
        )
        self.assertIn("accountSendMagicLinkMutation", result)
        self.assertIn("POST /v1/identity/auth/passwordless/magic-link ", result)
        self.assertIn("AccountController.SendMagicLink", result)
        self.assertIn("accountVerifyMagicLinkOptions", result)
        self.assertIn("AccountController.VerifyMagicLink", result)

    def test_operation_matches_partial_controller_and_typescript_hook(self):
        result = self.lookup("http", "organizationClientsEnableObservabilityMutation")
        self.assertIn("use-client-observability.ts:", result)
        self.assertIn("OrganizationClientsController.EnableObservability.cs:", result)
        self.assertIn("TelemetryLifecycleTests.cs:", result)
        self.assertIn("clients.EnableTelemetryAsync", result)
        self.assertIn("OrganizationClientService.Telemetry.cs:", result)

    def test_identity_scope_and_key_actions_find_their_backend_tests(self):
        scopes = self.lookup("http", "ScopesList")
        self.assertIn("Features/Scopes/GetApiScopes/ScopesControllerTests.cs:", scopes)
        self.assertIn("RegisterClient.tsx:", scopes)
        self.assertIn("direct call  apiScopeRepository.GetAllAsync", scopes)
        self.assertRegex(scopes, r"service candidate  IApiScopeRepository .*ApiScopeRepository\.cs:")
        self.assertNotIn("handler candidate", scopes)
        issue = self.lookup("http", "ApiKeysCreateApiKey")
        self.assertIn("ApiKeysController.CreateApiKey.cs:", issue)
        self.assertIn("ApiKeysControllerTests.CreateApiKey.cs:", issue)
        self.assertIn("HTTP body  CreateApiKeyRequest", issue)
        self.assertIn("direct call  createApiKey.ExecuteAsync", issue)
        self.assertRegex(issue, r"service candidate  CreateApiKeyWorkflow .*CreateApiKeyWorkflow\.cs:")

    def test_cross_folder_dispatch_from_constructor_and_typed_local(self):
        for key, request, handler in (
            ("StorageDownload", "GetPresignedUrlQuery", "GetPresignedUrlHandler.cs"),
            ("UserNotificationSettingsSetNotificationTypeEnabled", "SetChannelEnabledCommand",
             "SetChannelEnabledHandler.cs"),
        ):
            with self.subTest(operation=key):
                result = self.lookup("http", key)
                self.assertIn("bus call  bus.InvokeAsync", result)
                self.assertIn(f"message  {request}", result)
                self.assertIn("handler candidate  api/src/Modules/", result)
                self.assertIn(f"/{handler}:", result)
                self.assertIn("C# test", result)

    def test_unresolved_dispatch_is_not_inferred_from_an_adjacent_handler(self):
        trace = runpy.run_path(str(SCRIPTS / "wallow-navigate.py"))["action_trace"]
        files = [
            (Path("RootController.cs"), "partial class RootController(IMessageBus bus, IStore store);"),
            (Path("Read/ReadHandler.cs"), "public Task Handle(ReadQuery query) => Done();"),
            (Path("Shared/First.cs"), "public static Task Handle(SentEvent e) => Done();"),
            (Path("Shared/Second.cs"), "public Task HandleAsync(SentEvent e) => Done();"),
        ]
        body = """
            var hint = typeof(ReadQuery);
            // await bus.InvokeAsync(new ReadQuery());
            await store.ReadAsync();
            await bus.InvokeAsync(new MissingQuery());
            await bus.InvokeAsync(BuildRequest());
            var payload = new Shared.SentEvent();
            await bus.PublishAsync(payload);
        """
        lines = list(trace(files, "RootController", "Read/RootController.Read.cs:22", body))
        self.assertIn(("reference only", "ReadQuery"), lines)
        self.assertNotIn(("message", "ReadQuery"), lines)
        self.assertIn(("unresolved", "IStore.ReadAsync implementation"), lines)
        self.assertIn(("unresolved", "no first-parameter handler for MissingQuery"), lines)
        self.assertIn(("unresolved", "bus.InvokeAsync message type"), lines)
        self.assertEqual(
            [value for role, value in lines if role == "handler candidate"],
            ["Shared/First.cs:1", "Shared/Second.cs:1"],
        )

    def test_ambiguous_route_and_unknown_symbols(self):
        result = self.lookup("http", "/v1/identity/organizations", success=False)
        self.assertIn("OrganizationsCreate", result)
        self.assertIn("OrganizationsGetAll", result)
        self.assertIn("No match", self.lookup("http", "NoSuchOperation", success=False))
        self.assertIn(
            "No source references", self.lookup("message", "UnsentExample", success=False)
        )

    def test_inquiry_slice_and_transactional_publisher(self):
        route = self.lookup("http", "inquiriesSubmitMutation")
        self.assertIn("Features/SubmitInquiry/InquiriesController.SubmitInquiry.cs:", route)
        event = self.lookup("message", "InquirySubmittedEvent")
        self.assertIn("Wallow.Inquiries.Contracts/Events/InquirySubmittedEvent.cs:", event)
        self.assertIn("InquirySubmittedMapper.cs:", event)
        self.assertIn("CommitAsync", event)
        self.assertNotIn("Publication unverified", event)
        self.assertIn("Features/SubmitInquiry/SubmitInquiryHandler.cs:", event)
        self.assertNotIn("AddInquiryCommentHandler.cs:", event)

    def test_declaration_alone_does_not_establish_publication(self):
        event = self.lookup("message", "NotificationCreatedEvent")
        self.assertIn("Publication unverified", event)

    def test_command_across_module_boundary(self):
        route = self.lookup("http", "POST", "/v1/storage/upload")
        self.assertIn("UploadFileCommand", route)
        result = self.lookup("message", "UploadFileCommand")
        self.assertIn("InvokeAsync", result)
        self.assertIn("Wallow.Shared.Contracts/Storage/Commands/UploadFileCommand.cs:", result)
        self.assertIn("UploadFileValidator.cs:", result)
        self.assertIn("UploadFileHandler.cs:", result)

    def test_overloads_static_and_instance_handlers(self):
        result = self.lookup("message", "OrganizationDeletedEvent")
        handlers = [line for line in result.splitlines() if line.strip().startswith("handler ")]
        self.assertEqual(len(handlers), 5)
        self.assertIn("AuthAuditEventHandlers.cs:", result)
        self.assertIn("TelemetryProvisioningHandler.cs:", result)
        self.assertIn("OrganizationService.cs:", result)

    def test_publisher_is_not_a_consumer(self):
        result = self.lookup("message", "DeliverPushCommand")
        self.assertRegex(result, r"PublishAsync +.*SendPushHandler\.cs:")
        self.assertRegex(result, r"handler +.*DeliverPushHandler\.cs:")
        self.assertNotRegex(result, r"handler +.*SendPushHandler\.cs:")

    def test_qualified_event_and_outbox_wrapper(self):
        self.assertRegex(
            self.lookup("message", "InquirySubmittedEvent"),
            r"mapper +.*InquirySubmittedMapper\.cs:",
        )
        self.assertRegex(
            self.lookup("message", "ClientRegisteredEvent"),
            r"CommitAndPublishAsync +.*OrganizationClientService\.cs:",
        )

    def test_corrupt_download_fails_before_extraction(self):
        with tempfile.TemporaryDirectory() as tmp:
            curl = Path(tmp, "curl")
            curl.write_text("#!/bin/sh\nprintf invalid > release.tar.gz\n")
            curl.chmod(0o700)
            result = subprocess.run(
                ["bash", SCRIPTS / "codebase-memory.sh", "setup"],
                env={
                    **os.environ,
                    "PATH": tmp + os.pathsep + os.environ["PATH"],
                    "XDG_CACHE_HOME": tmp,
                },
                capture_output=True,
                check=False,
                text=True,
            )
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("FAILED", result.stderr)
            self.assertFalse(list(Path(tmp).rglob("codebase-memory-mcp")))
            self.assertEqual(result.stdout, "")


if __name__ == "__main__":
    unittest.main()
