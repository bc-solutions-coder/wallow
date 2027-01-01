import assert from "node:assert/strict";
import { test } from "node:test";
import { setTimeout as delay } from "node:timers/promises";
import { chromium } from "playwright";
import { signingKey, startHost } from "./host.mjs";

const chromiumTimeoutMs = 15_000;
const offlineMs = 61_000;
const forbidden = 403;
const conflict = 409;
const unauthorized = 401;
const webPush = 2;
const latest = -1;
const firstDevice = 0;
const singleRegistration = 1;

// Chromium's PushManager requires a live vendor. Only replace the subscription
// boundary in this test profile. Permission, SW lifecycle and display are native.
function installPushManager(publicKey) {
  const storage = "synthetic-subscription";
  PushManager.prototype.getSubscription = () => {
    const stored = localStorage.getItem(storage);
    if (!stored) {
      return Promise.resolve(null);
    }
    const { endpoint, key } = JSON.parse(stored);
    return Promise.resolve({
      endpoint,
      options: {
        applicationServerKey: Uint8Array.fromBase64(key, { alphabet: "base64url" }).buffer,
      },
      toJSON: () => ({
        endpoint,
        expirationTime: null,
        keys: { auth: "AAAAAAAAAAAAAAAAAAAAAA", p256dh: publicKey },
      }),
      unsubscribe: () => {
        if (localStorage.getItem("fail-unsubscribe")) {
          return Promise.resolve(false);
        }
        localStorage.removeItem(storage);
        return Promise.resolve(true);
      },
    });
  };
  PushManager.prototype.subscribe = async function subscribe(options) {
    if (
      Notification.permission !== "granted" ||
      !options.userVisibleOnly ||
      (await this.getSubscription())
    ) {
      throw new Error("Unexpected subscription request");
    }
    localStorage.setItem(
      storage,
      JSON.stringify({
        endpoint: `https://push.example.test/${crypto.randomUUID()}`,
        key: options.applicationServerKey,
      }),
    );
    return this.getSubscription();
  };
}

async function waitForStatus(page, expected) {
  await page.getByText(expected, { exact: true }).waitFor();
}

async function click(page, id, expected) {
  await page.locator(`#${id}`).click();
  await waitForStatus(page, expected);
}

async function launch(t) {
  const { origin, state } = await startHost(t);
  // Headless Shell always denies notifications. Use Playwright's full Chromium.
  const browser = await chromium.launch({ channel: "chromium" });
  t.after(() => browser.close());
  const context = await browser.newContext();
  context.setDefaultTimeout(chromiumTimeoutMs);
  await context.addInitScript(installPushManager, signingKey().publicKey);
  return { context, origin, state };
}

test("permission, rotation, reconciliation and logout before account change", async (t) => {
  const { context, origin, state } = await launch(t);
  await context.grantPermissions([], { origin });
  const page = await context.newPage();
  await page.goto(`${origin}/login/alice`);
  await waitForStatus(page, "Ready");
  await click(page, "subscribe", "Permission denied");
  assert.deepEqual(state.registrations, []);
  const noCsrf = await page.request.post(`${origin}/api/v1/push/send`);
  assert.equal(noCsrf.status(), forbidden);
  assert.equal(state.queue, undefined);

  await context.grantPermissions(["notifications"], { origin });
  await click(page, "subscribe", "Subscribed");
  const [first] = state.registrations;
  assert.deepEqual(Object.keys(first).toSorted(), ["platform", "signingKeyId", "subscription"]);
  assert.equal(first.platform, webPush);
  assert.equal(first.signingKeyId, state.key.keyId);
  assert.ok(first.subscription.keys.auth && first.subscription.keys.p256dh);
  await page.reload();
  await waitForStatus(page, "Subscribed");
  assert.deepEqual(state.registrations.at(latest), first);

  state.key = signingKey();
  await page.reload();
  await waitForStatus(page, "Subscribed");
  assert.equal(state.registrations.at(latest).signingKeyId, state.key.keyId);
  assert.equal(state.devices.length, singleRegistration);
  assert.notEqual(state.devices[firstDevice].token, first.subscription.endpoint);

  const failure = "Failed. Retry before switching accounts.";
  state.failDelete = true;
  await click(page, "logout", failure);
  assert.deepEqual(state.logouts, []);
  assert.equal(state.devices.length, singleRegistration);
  const switchAttempt = await page.request.get(`${origin}/login/bob`);
  assert.equal(switchAttempt.status(), conflict);
  state.failDelete = false;
  // Even if the session expires mid-cleanup, Bob cannot claim the endpoint
  // or clear Alice's pending removal.
  await context.clearCookies();
  await page.goto(`${origin}/login/bob`);
  const original = "Sign back in with the original account to finish cleanup.";
  await waitForStatus(page, original);
  await click(page, "subscribe", original);
  assert.equal(state.devices.length, singleRegistration);
  assert.equal(state.devices[firstDevice].userId, "alice");
  await context.clearCookies();
  await page.evaluate(() => localStorage.setItem("fail-unsubscribe", "true"));
  await page.goto(`${origin}/login/alice`);
  await waitForStatus(page, failure);
  assert.deepEqual(state.devices, []);
  assert.deepEqual(state.logouts, []);
  await page.evaluate(() => localStorage.removeItem("fail-unsubscribe"));
  await page.reload();
  await waitForStatus(page, "Unsubscribed");
  assert.deepEqual(state.devices, []);
  await click(page, "subscribe", "Subscribed");
  const [old] = state.devices;
  const otherApp = {
    ...old,
    id: "other-app",
    app: "another",
    token: "https://push.example.test/another",
  };
  state.devices.push(otherApp);
  // Simulate a browser which already discarded its subscription before logout.
  await page.evaluate(() => localStorage.removeItem("synthetic-subscription"));
  await page.locator("#logout").click();
  await page.waitForURL(`${origin}/done**`);
  assert.deepEqual(state.logouts, [[otherApp]]);
  assert.deepEqual(state.devices, [otherApp]);
  const current = await page.request.get(`${origin}/bff/user`);
  assert.equal(current.status(), unauthorized);
  await page.goto(`${origin}/login/bob`);
  await waitForStatus(page, "Ready");
  await click(page, "subscribe", "Subscribed");
  const bob = state.devices.find((device) => device.userId === "bob");
  assert.notEqual(bob.token, old.token);
  // Remote deregistration must survive the next browser visit.
  state.devices = [otherApp];
  await page.reload();
  await waitForStatus(page, "Unsubscribed");
  assert.deepEqual(state.devices, [otherApp]);
  await click(page, "subscribe", "Subscribed");
  await click(page, "unsubscribe", "Unsubscribed");
  assert.deepEqual(state.devices, [otherApp]);

  // The API commits a new registration, but the browser receives a 503 and
  // then loses the subscription. Preserve Bob's other device during cleanup.
  state.devices.push(bob);
  await page.route(
    "**/api/v1/push/devices",
    async (route) => {
      await route.fetch();
      await route.fulfill({ status: 503 });
    },
    { times: 1 },
  );
  await click(page, "subscribe", failure);
  const committed = state.devices.at(latest);
  assert.equal(committed.userId, "bob");
  assert.notEqual(committed.id, bob.id);
  await page.evaluate(() => localStorage.removeItem("synthetic-subscription"));
  const stored = await page.evaluate(() => Object.values(localStorage));
  assert.ok(!stored.some((value) => value.includes(committed.token)));
  await page.locator("#logout").click();
  await page.waitForURL(`${origin}/done**`);
  assert.deepEqual(state.logouts.at(latest), [otherApp, bob]);
  assert.deepEqual(state.devices, [otherApp, bob]);
  assert.deepEqual(await page.evaluate(() => Object.keys(localStorage)), []);
});

test("a session swap between identity and device lookup preserves pending removal", async (t) => {
  const { context, origin, state } = await launch(t);
  await context.grantPermissions(["notifications"], { origin });
  const page = await context.newPage();
  const pushRequests = [];
  page.on("request", (request) => {
    if (request.url().startsWith(`${origin}/api/v1/push/`)) {
      pushRequests.push(request.headers());
    }
  });
  await page.goto(`${origin}/login/alice`);
  await click(page, "subscribe", "Subscribed");
  await click(page, "send", "Request accepted");
  const [alice] = state.devices;

  // Hold Alice's real BFF user response while another sign-in replaces both
  // session cookies. Device lookup now runs with Bob's session.
  await page.route(
    "**/bff/user",
    async (route) => {
      const response = await route.fetch();
      await context.clearCookies();
      await context.request.get(`${origin}/login/bob`);
      await route.fulfill({ response });
    },
    { times: 1 },
  );
  const lookup = page.waitForResponse("**/api/v1/push/devices");
  await page.locator("#logout").click();
  const rejected = await lookup;
  assert.equal(rejected.status(), forbidden);
  await waitForStatus(page, "Failed. Retry before switching accounts.");
  assert.deepEqual(state.logouts, []);
  assert.deepEqual(state.devices, [alice]);
  await page.reload();
  await waitForStatus(page, "Sign back in with the original account to finish cleanup.");

  await context.clearCookies();
  await page.goto(`${origin}/login/alice`);
  await waitForStatus(page, "Unsubscribed");
  assert.deepEqual(state.devices, []);
  for (const headers of pushRequests) {
    assert.equal(headers["x-wallow-expected-subject"], "alice");
    assert.equal(headers["x-wallow-expected-organization"], "one");
  }
});

async function displayed(worker) {
  const [notification] = await worker.evaluate(async () => {
    const notifications = await globalThis.registration.getNotifications();
    return notifications.map((item) => ({
      title: item.title,
      body: item.body,
      url: item.data.url,
    }));
  });
  return notification;
}

// A script-created click lacks OS user activation. Capture the actual navigation
// request from the worker and await its task instead of opening a window.
function clickNotification(worker) {
  return worker.evaluate(async () => {
    const [notification] = await globalThis.registration.getNotifications();
    const event = new NotificationEvent("notificationclick", { notification });
    let target;
    let completion;
    globalThis.clients.openWindow = (url) => {
      target = url;
      return Promise.resolve(null);
    };
    event.waitUntil = (task) => {
      completion = task;
    };
    globalThis.dispatchEvent(event);
    await completion;
    return target;
  });
}

test("organization audience and closed-tab delivery after 61 seconds offline", async (t) => {
  const { context, origin, state } = await launch(t);
  await context.grantPermissions(["notifications"], { origin });
  // An about:blank DevTools target keeps the browser alive with no consumer tab.
  const monitor = await context.newPage();
  const cdp = await context.newCDPSession(monitor);
  let registrationId;
  cdp.on("ServiceWorker.workerRegistrationUpdated", ({ registrations }) => {
    for (const registration of registrations) {
      if (registration.scopeURL === `${origin}/app/`) {
        registrationId = registration.registrationId;
      }
    }
  });
  await cdp.send("ServiceWorker.enable");
  const page = await context.newPage();
  await page.goto(`${origin}/login/alice`);
  await click(page, "subscribe", "Subscribed");
  const [device] = state.devices;
  state.devices.push(
    { ...device, id: "other-app", app: "another", token: "https://push.example.test/another" },
    { ...device, id: "other-org", organization: "two", token: "https://push.example.test/two" },
    { ...device, id: "other-user", userId: "bob", token: "https://push.example.test/bob" },
  );
  await click(page, "send", "Request accepted");
  assert.deepEqual(state.queue.message, {
    title: "Wallow",
    body: "Push self-test",
    notificationType: "Alert",
    clickPath: "/app/inbox",
  });
  assert.deepEqual(
    state.queue.targets.map((target) => target.id),
    [device.id, "other-app"],
  );
  assert.ok(registrationId);
  await page.close();
  assert.deepEqual(
    context.pages().map((tab) => tab.url()),
    ["about:blank"],
  );
  await context.setOffline(true);
  assert.equal(await monitor.evaluate(() => navigator.onLine), false);
  await delay(offlineMs);
  await context.setOffline(false);

  // DevTools supplies the payload a push service would deliver after reconnect.
  async function deliver(clickPath) {
    const { title, body } = state.queue.message;
    await cdp.send("ServiceWorker.deliverPushMessage", {
      origin,
      registrationId,
      data: JSON.stringify({ title, body, clickPath }),
    });
    let worker;
    await t.waitFor(
      async () => {
        [worker] = context.serviceWorkers();
        assert.ok(worker);
        assert.ok(await displayed(worker));
      },
      { timeout: chromiumTimeoutMs },
    );
    return worker;
  }
  const worker = await deliver(state.queue.message.clickPath);
  const url = `${origin}/app/inbox`;
  assert.deepEqual(await displayed(worker), { title: "Wallow", body: "Push self-test", url });
  assert.equal(await clickNotification(worker), url);
  await t.waitFor(async () => assert.equal(await displayed(worker), undefined));
  const malicious = await deliver("//example.test/escape");
  assert.equal(await clickNotification(malicious), `${origin}/`);
  await t.waitFor(async () => assert.equal(await displayed(malicious), undefined));
  // Also cover data stored by an older worker that skipped validation.
  await malicious.evaluate(() =>
    globalThis.registration.showNotification("Untrusted", {
      data: { url: "https://example.test/escape" },
    }),
  );
  assert.equal(await clickNotification(malicious), `${origin}/`);
});
