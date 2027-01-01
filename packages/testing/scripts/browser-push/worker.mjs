import { resolveWebPushClickUrl } from "@bc-solutions-coder/sdk";

globalThis.addEventListener("push", (event) => {
  let payload;
  try {
    payload = event.data?.json();
  } catch {
    payload = null;
  }
  const title = typeof payload?.title === "string" ? payload.title : "Notification";
  const body = typeof payload?.body === "string" ? payload.body : "Open the app for details.";
  const url = resolveWebPushClickUrl(payload?.clickPath, globalThis.location.origin);
  event.waitUntil(globalThis.registration.showNotification(title, { body, data: { url } }));
});

async function openNotification(notification) {
  notification.close();
  const { origin } = globalThis.location;
  const stored = notification.data?.url;
  const path =
    typeof stored === "string" && stored.startsWith(`${origin}/`)
      ? stored.slice(origin.length)
      : "/";
  const url = resolveWebPushClickUrl(path, origin);
  const windows = await globalThis.clients.matchAll({ type: "window", includeUncontrolled: true });
  const existing = windows.find((client) => client.url === url);
  return existing ? existing.focus() : globalThis.clients.openWindow(url);
}

globalThis.addEventListener("notificationclick", (event) =>
  event.waitUntil(openNotification(event.notification)),
);
