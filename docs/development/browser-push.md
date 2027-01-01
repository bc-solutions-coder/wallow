# Browser Web Push

Wallow sends encrypted browser notifications for authenticated users in an organization.
The consumer's BFF owns authentication; the browser never needs a Wallow access token or
VAPID private key. Web Push uses platform `2`; FCM and APNs continue to use native token strings.

## Provision organization signing keys

An administrator with `PushConfigWrite` calls
`POST /v1/admin/push/config/web-push/keys` with
`{"subject":"mailto:push@example.com"}`. Wallow generates a P-256 signing key, encrypts
its private material in organization credential storage, and returns only `keyId` and
`publicKey`. Use a real monitored contact address or HTTPS contact URL for the subject.
The first key enables a new configuration; rotation preserves an existing configuration's
enabled/disabled state.

Ordinary users discover the current public key at
`GET /v1/push/web-push/public-key`. Missing, disabled or fully retired configuration returns
`409 WebPush.Unavailable`. Public keys are not secrets; the endpoint's authentication enforces
organization selection. Neither discovery nor key-management responses return private keys.

One organization owns the signing identity. Delivery reaches a user's active registrations
across that organization, not just one developer application. Applications sharing a browser
subscription must share its signing identity. This integration supports a single organization
per browser application; it does not implement organization switching or application-specific
push audiences.

## Subscribe through the SDK

Mount the SDK BFF API proxy as usual. Serve a bundled service worker at `/push-worker.js`
from the consumer origin, with scope `/`. Install/register it before enabling the subscription
button. Call the following function from a user click. Browser permission and subscription
must be voluntary. HTTPS is required outside browser-supported localhost development.

```ts
import {
  createWallowSdk,
  pushDevicesDeregisterDevice,
  pushDevicesGetUserDevices,
  pushDevicesGetWebPushPublicKey,
  pushDevicesRegisterDevice,
} from "@bc-solutions-coder/sdk";

export async function subscribeToPush() {
  if ((await Notification.requestPermission()) !== "granted") return;
  const session = await fetch("/bff/user", { cache: "no-store" });
  if (!session.ok) throw new Error("Sign in before subscribing");
  const { sub, organizationId } = await session.json();
  if (!sub || !organizationId) throw new Error("Missing user or organization");
  const { client } = createWallowSdk({ baseUrl: "/api" });
  const push = {
    client,
    headers: {
      "x-wallow-expected-subject": sub,
      "x-wallow-expected-organization": organizationId,
    },
  };
  const registration = await navigator.serviceWorker.ready;
  const current = await pushDevicesGetWebPushPublicKey(push);
  let subscription = await registration.pushManager.getSubscription();
  const devices = await pushDevicesGetUserDevices(push);
  const device = devices.find((item) => item.token === subscription?.endpoint);

  // A new applicationServerKey requires a new browser subscription.
  const browserKey = subscription?.options.applicationServerKey;
  const encodedKey = browserKey
    ? btoa(String.fromCharCode(...new Uint8Array(browserKey)))
        .replaceAll("+", "-")
        .replaceAll("/", "_")
        .replace(/=+$/, "")
    : null;
  if (subscription && encodedKey !== current.publicKey) {
    if (device) {
      await pushDevicesDeregisterDevice({ ...push, path: { id: device.id } });
    }
    const removed = await subscription.unsubscribe();
    if (!removed && (await registration.pushManager.getSubscription())) {
      throw new Error("Previous subscription is still active");
    }
    subscription = null;
  }
  subscription ??= await registration.pushManager.subscribe({
    userVisibleOnly: true,
    applicationServerKey: current.publicKey,
  });
  const serialized = subscription.toJSON();
  const p256dh = serialized.keys?.p256dh;
  const auth = serialized.keys?.auth;
  if (!p256dh || !auth) throw new Error("Browser did not provide subscription keys");
  await pushDevicesRegisterDevice({
    ...push,
    body: {
      platform: 2,
      subscription: {
        endpoint: subscription.endpoint,
        expirationTime: subscription.expirationTime,
        keys: { p256dh, auth },
      },
      signingKeyId: current.keyId,
    },
  });
}
```

Web Push requests omit `token`. The typed `subscription` contains the browser's endpoint,
keys and optional expiration time; `signingKeyId` identifies Wallow's signing version.
Requests with native tokens and browser subscription fields mixed together fail validation.
Endpoint identity determines repeat registration, independently of JSON field ordering.
An active endpoint cannot be claimed by another user. Updated encryption material creates a
new registration ID so queued work for the old registration cannot reach its replacement.
Endpoints must use HTTPS on port 443. The sender blocks private/internal destinations,
redirects and DNS rebinding; arbitrary vendor-specific endpoint formats are not assumed.

## Unsubscribe and switch accounts

Bind local state to the authenticated organization and subject from `/bff/user`. Capture
that identity once per action and pass the same expected subject and organization headers
on **every** push SDK call, including reads and self-tests. If another tab switches sessions,
the [BFF proxy](https://github.com/bc-solutions-coder/wallow/blob/main/packages/sdk/src/server/proxy.ts) rejects mismatched requests with
HTTP 403. Keep pending removal and ownership intact on failure. Pass the original session's
`csrfToken` to `logout({ csrfToken })` so a late cookie change cannot log out another user.

Before registering, save a SHA-256 fingerprint of the endpoint. The server may commit even
if the response or the subsequent device lookup is lost. Replace the fingerprint with the
registration ID after enrollment. Keep either value until confirmed removal, so cleanup
can identify the device even after the browser drops its subscription. Avoid caching the
subscription or sending keys to logs.

Record a pending removal before calling the API.

1. With the original session active, get the subscription and list active registrations via
   `pushDevicesGetUserDevices`. Deregister the matching Web Push endpoint or remembered device
   ID. For an unconfirmed registration, compare the saved fingerprint against the SHA-256
   fingerprints of that user's Web Push tokens. Leave other applications' devices alone.
2. After the server confirms removal, unsubscribe locally. A rejected promise or a `false`
   result with a subscription still present needs a retry. Close old notifications and clear
   local registration state only when both operations have succeeded.
3. Finish logout or switch accounts only after this cleanup. On failure, show an error and
   retry pending removal on the next authenticated visit **before** any automatic enrollment.
   A device removed on the server can still have a local subscription. Re-registering it
   would undo the user's opt-out. If the server registration has disappeared, require fresh
   consent before registering again.

Do not rely solely on `pushsubscriptionchange`. An inactive service worker may lack a usable
BFF session. If the original session has expired, reauthenticate as the original account to
finish cleanup. A different user cannot remove the old registration.

## Display and open a notification

Bundle this worker with the SDK. A push payload has `title`, `body` and optional `clickPath`.
The destination is a local absolute path, resolved against the **consumer** origin. It is
not resolved against Wallow's API or the browser vendor's push-service origin.

```js
import { resolveWebPushClickUrl } from "@bc-solutions-coder/sdk";

self.addEventListener("push", (event) => {
  let payload;
  try {
    payload = event.data?.json();
  } catch {
    payload = null;
  }
  const title = typeof payload?.title === "string" ? payload.title : "Notification";
  const body = typeof payload?.body === "string" ? payload.body : "Open the app for details.";
  const url = resolveWebPushClickUrl(payload?.clickPath, self.location.origin);
  event.waitUntil(self.registration.showNotification(title, { body, data: { url } }));
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  // Revalidate notification data at the navigation boundary.
  const stored = event.notification.data?.url;
  const path =
    typeof stored === "string" && stored.startsWith(self.location.origin + "/")
      ? stored.slice(self.location.origin.length)
      : "/";
  const url = resolveWebPushClickUrl(path, self.location.origin);
  event.waitUntil(
    (async () => {
      const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
      const existing = windows.find((window) => window.url === url);
      if (existing) await existing.focus();
      else await self.clients.openWindow(url);
    })(),
  );
});
```

This is the classic service-worker integration. Always display a visible notification for
push receipt. Action-button UI and declarative push are outside this contract. The SDK's
`resolveWebPushClickUrl` rejects external, scheme-relative and backslash destinations and
falls back to the consumer home page.

Use `pushDevicesSendPush` with `title`, `body`, `notificationType` and optional `clickPath`
for an ordinary user's self-test. Use `Alert` for `notificationType` unless the operator has
allowed another type in the [managed push settings](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Delivery/ManagedPushOptions.cs).
It targets only that user and respects push preferences. Keep JSON payloads within 3993
UTF-8 bytes, including field names and escaping. Encryption overhead raises this to the
interoperable 4096-byte wire limit.

## Rotate and retire keys

1. Call the privileged key-creation endpoint again. It makes a new current version and retains
   earlier versions for existing subscriptions.
2. On a consumer visit, run the reconciliation above to create a fresh subscription with the
   current public key. Existing active registrations can repeat-register their retained version;
   new registrations must use the current version.
3. Inspect `GET /v1/admin/push/config/web-push/keys`. It returns public metadata with `current`
   and `retired` flags. After the chosen migration window, call
   `DELETE /v1/admin/push/config/web-push/keys/{keyId}` to retire an old version. Repeating this
   operation is safe. It removes private signing material but retains an immutable public
   tombstone; a retired key cannot be revived under another identifier.
4. Dormant browsers still using that version must resubscribe on their next visit. Retiring
   the current version leaves no discoverable current key until a new key is generated.

For compromise, retire the affected key immediately instead of waiting for migration.
A request already sent to a push service cannot be recalled by retirement. Retirement prevents
subsequent sender attempts from using that key; it cannot revoke an attacker's stolen private
key at every vendor push service. Clients must replace the affected browser subscriptions.

The generic credential-upload API remains available to trusted administrators for provisioning
and validates the complete keyring. Preserve every previous public key/version, set retired
private keys to null, and never reuse identifiers or public keys. Whole Web Push configuration
deletion is rejected to preserve retirement history; disable the configuration or retire its
keys instead. Native-platform configuration deletion is unaffected. Organization credentials are authoritative; there is no deployment-level Web Push key fallback.

## Understand results and verify delivery

HTTP 204 means Wallow processed the request. The same response covers opt-outs and empty
audiences, where no provider receives a request. A self-test returns `409 WebPush.Unavailable`
only when all active targets are Web Push devices with unavailable signing keys. A mixed
audience can still reach eligible devices. A provider result of `Accepted` confirms handoff
to the push service. Browser receipt and display need separate verification.

404 and 410 delivery responses deactivate only the matching registration version.
Authentication errors preserve subscriptions. The [direct sender](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Services/WebPushProtocol.cs)
allows retries for explicit 429 and 5xx responses. A lost connection or timeout can hide a
successful send, so managed delivery records an unknown outcome and avoids an automatic
replay. [Managed retries](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Domain/Delivery/DeliveryProgress.cs)
allow up to two retries. [Web Push dispatch](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Delivery/PushDispatchWorker.cs)
honors `Retry-After` delays up to 24 hours when the next attempt fits within the operation's
remaining lifetime. Each attempt rechecks the current registration and signing-key state. The Web Push
provider excludes endpoints, encryption secrets and raw vendor error bodies from its errors.

## Run the disposable consumer

From the repository root with workspace dependencies installed, run the
[Chromium journey](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/scripts/browser-push/journey.mjs).

```bash
pnpm --filter ./packages/testing exec playwright install --with-deps chromium
node --test packages/testing/scripts/browser-push/journey.mjs
```

The [local host](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/scripts/browser-push/host.mjs) serves an isolated
[consumer](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/scripts/browser-push/consumer.mjs) and
[service worker](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/scripts/browser-push/worker.mjs) on loopback.
The tests use the workspace SDK, BFF session cookies, CSRF checks and logout handler.
They run full headless Chromium because Headless Shell denies notification permission.
No Wallow deployment, provider account or signing secret is needed.

The test grants and denies permission, rotates the public key, retries failed removal,
switches accounts and checks which devices the synthetic API selects. A second sign-in
between identity lookup and device listing must leave pending cleanup intact. It closes all app
tabs, keeps Chromium offline for 61 seconds and then injects a queued payload through
DevTools. It checks the browser's displayed notifications and captures the URL requested by
a simulated click. The issuer, API, subscription and push transport are test doubles.
This run cannot verify server audience selection, vendor retention, OS display or OS clicks.

## Verify on a provisioned browser

Before enabling a route for production, record the browser, OS, permission prerequisites
and observed results for each supported platform. iOS/iPadOS Web Push requires a supported
Home Screen web app. Use isolated test accounts, the real API and an actual push service.

1. Deny permission and check that no device appears. Grant permission and subscribe in two
   applications belonging to the same organization. Register controls for another user and
   another organization. Send a self-test and check that only the first user's devices in
   the selected organization receive it.
2. Close the receiving tab and take that browser offline. From another signed-in device
   send a self-test, wait more than 60 seconds, then reconnect. Direct Web Push requests an
   86,400-second TTL. Record the send and receipt times and check the visible title and
   body. Click it and confirm that only the consumer's origin opens.
3. Rotate the key, revisit and confirm a new registration replaces the old one. Unsubscribe,
   try another send and verify absence on that device. Re-enroll and confirm receipt again.
4. Interrupt removal, restore connectivity and revisit. Check the old registration is gone
   before switching accounts. A send for the original account must no longer reach this
   browser.

Never include live endpoints, keys, cookies or tokens in the evidence. One browser run
cannot certify other browsers.

Protocol references: [RFC 8291](https://www.rfc-editor.org/rfc/rfc8291.html),
[RFC 8292](https://www.rfc-editor.org/rfc/rfc8292.html),
[RFC 8030](https://www.rfc-editor.org/rfc/rfc8030.html), and
[WebKit's browser prerequisites](https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/).
