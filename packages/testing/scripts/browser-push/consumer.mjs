import {
  createWallowSdk,
  logout,
  pushDevicesDeregisterDevice,
  pushDevicesGetUserDevices,
  pushDevicesGetWebPushPublicKey,
  pushDevicesRegisterDevice,
  pushDevicesSendPush,
} from "@bc-solutions-coder/sdk";

const { client } = createWallowSdk({ baseUrl: "/api" });
const platform = 2;
const ownerKey = "push-owner";
const pending = "push-removal-pending";
const registeredId = "push-device-id";
const unconfirmed = "push-unconfirmed-endpoint";

async function fingerprint(endpoint) {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(endpoint));
  return new Uint8Array(digest).toHex();
}

async function removeSubscription({ registration, push }) {
  // Persist intent first. A failed DELETE or browser unsubscribe must never turn
  // into a fresh registration on the next visit.
  localStorage.setItem(pending, "true");
  const manager = registration.pushManager;
  const subscription = await manager.getSubscription();
  const devices = await pushDevicesGetUserDevices(push);
  const id = localStorage.getItem(registeredId);
  const expected = localStorage.getItem(unconfirmed);
  await Promise.all(
    devices.map(async (device) => {
      if (device.platform !== platform) {
        return;
      }
      if (
        device.token === subscription?.endpoint ||
        device.id === id ||
        (expected && (await fingerprint(device.token)) === expected)
      ) {
        await pushDevicesDeregisterDevice({ ...push, path: { id: device.id } });
      }
    }),
  );
  if (subscription && !(await subscription.unsubscribe()) && (await manager.getSubscription())) {
    throw new Error("Browser subscription still active");
  }
  for (const notification of await registration.getNotifications()) {
    notification.close();
  }
  localStorage.removeItem(ownerKey);
  localStorage.removeItem(registeredId);
  localStorage.removeItem(unconfirmed);
  localStorage.removeItem(pending);
  return "Unsubscribed";
}

function browserKey(subscription) {
  const key = subscription.options.applicationServerKey;
  return key
    ? btoa(String.fromCodePoint(...new Uint8Array(key)))
        .replaceAll("+", "-")
        .replaceAll("/", "_")
        .replace(/=+$/u, "")
    : null;
}

async function subscribe(context) {
  const { registration, push, owner } = context;
  if (localStorage.getItem(pending) || localStorage.getItem(unconfirmed)) {
    await removeSubscription(context);
  }

  const manager = registration.pushManager;
  const current = await pushDevicesGetWebPushPublicKey(push);
  let subscription = await manager.getSubscription();
  if (subscription && browserKey(subscription) !== current.publicKey) {
    await removeSubscription(context);
    subscription = null;
  }
  localStorage.setItem(ownerKey, owner);
  subscription ??= await manager.subscribe({
    userVisibleOnly: true,
    applicationServerKey: current.publicKey,
  });
  const serialized = subscription.toJSON();
  if (!serialized.keys?.auth || !serialized.keys.p256dh) {
    throw new Error("Missing subscription keys");
  }
  // The API can commit even if its response or the device list is lost. A
  // fingerprint lets us recover the ID without retaining the endpoint itself.
  localStorage.setItem(unconfirmed, await fingerprint(subscription.endpoint));
  await pushDevicesRegisterDevice({
    ...push,
    body: { platform, signingKeyId: current.keyId, subscription: serialized },
  });

  // Register returns 204. Remember just the ID so logout can revoke a server
  // association even after Chromium has already discarded its subscription.
  const devices = await pushDevicesGetUserDevices(push);
  const active = devices.find(
    (device) => device.token === subscription.endpoint && device.platform === platform,
  );
  if (!active) {
    throw new Error("Server registration missing");
  }
  localStorage.setItem(registeredId, active.id);
  localStorage.removeItem(unconfirmed);
  return "Subscribed";
}

async function reconcile(context) {
  const { registration, push } = context;
  if (localStorage.getItem(pending) || localStorage.getItem(unconfirmed)) {
    return removeSubscription(context);
  }
  const id = localStorage.getItem(registeredId);
  if (!id) {
    return "Ready";
  }
  // An explicit server-side removal ends consent. Do not resurrect it just
  // because a browser kept an old subscription.
  const subscription = await registration.pushManager.getSubscription();
  const devices = await pushDevicesGetUserDevices(push);
  const active = devices.some(
    (device) => device.id === id && device.token === subscription?.endpoint,
  );
  if (Notification.permission !== "granted" || !active) {
    return removeSubscription(context);
  }
  return subscribe(context);
}

async function send({ push }) {
  await pushDevicesSendPush({
    ...push,
    body: {
      title: "Wallow",
      body: "Push self-test",
      notificationType: "Alert",
      clickPath: "/app/inbox",
    },
  });
  return "Request accepted";
}

async function signOut(context) {
  await removeSubscription(context);
  await logout({ csrfToken: context.csrfToken });
  return "Signing out";
}

const controls = document.querySelector("fieldset");
const status = document.querySelector("output");
async function run(action) {
  controls.disabled = true;
  status.textContent = "Working";
  try {
    if (
      action === subscribe &&
      Notification.permission !== "granted" &&
      (await Notification.requestPermission()) !== "granted"
    ) {
      status.textContent = "Permission denied";
      return;
    }
    const session = await fetch("/bff/user", { cache: "no-store" });
    if (!session.ok) {
      throw new Error("Missing BFF session");
    }
    const { sub, organizationId, csrfToken } = await session.json();
    if (!sub || !organizationId || !csrfToken) {
      throw new Error("Missing identity");
    }
    const owner = JSON.stringify([organizationId, sub]);
    const previous = localStorage.getItem(ownerKey);
    if (previous && previous !== owner) {
      status.textContent = "Sign back in with the original account to finish cleanup.";
      return;
    }
    // Another tab can replace the session during any await. The BFF verifies
    // these expectations against the current session before every API call.
    const push = {
      client,
      headers: {
        "x-wallow-expected-subject": sub,
        "x-wallow-expected-organization": organizationId,
      },
    };
    const registration = await navigator.serviceWorker.ready;
    status.textContent = await action({ registration, push, owner, csrfToken });
  } catch {
    status.textContent = "Failed. Retry before switching accounts.";
  } finally {
    controls.disabled = false;
  }
}

for (const [id, action] of Object.entries({
  subscribe,
  send,
  unsubscribe: removeSubscription,
  logout: signOut,
})) {
  document.querySelector(`#${id}`).addEventListener("click", () => run(action));
}
async function start() {
  try {
    await navigator.serviceWorker.register("/worker.js", { scope: "/app/" });
    await run(reconcile);
  } catch {
    status.textContent = "Service worker unavailable";
  }
}
document.addEventListener("DOMContentLoaded", start);
