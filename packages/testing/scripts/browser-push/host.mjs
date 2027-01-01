// Local only. Vite loads both halves of the SDK from the workspace. The issuer,
// authenticated users and API upstream are synthetic, the BFF is the real one.
import { createECDH, randomUUID } from "node:crypto";
import { once } from "node:events";
import { createServer } from "node:http";
import { join } from "node:path";
import { build, runnerImport } from "vite";

const html = `<!doctype html><title>Disposable Web Push consumer</title>
<fieldset disabled>
<button id="subscribe">Subscribe</button>
<button id="send">Send</button>
<button id="unsubscribe">Unsubscribe</button>
<button id="logout">Log out</button>
</fieldset><output></output><script src="/consumer.js"></script>`;

const vite = { configFile: false, root: import.meta.dirname, logLevel: "error" };
async function bundle(name) {
  const result = await build({
    ...vite,
    build: {
      write: false,
      lib: { entry: join(import.meta.dirname, name), formats: ["iife"], name: "Consumer" },
    },
  });
  const [buildResult] = Array.isArray(result) ? result : [result];
  const [entry] = buildResult.output;
  return entry.code;
}

export function signingKey() {
  return { keyId: randomUUID(), publicKey: createECDH("prime256v1").generateKeys("base64url") };
}

const noContent = () => new Response(null, { status: 204 });

// Keep this model deliberately small. Server tests own dispatch, policy,
// encryption and provider behavior. This records what the browser requests.
function upstream(state, sessions) {
  return async (url, init) => {
    const request = new Request(url, init);
    const user = sessions.get(request.headers.get("authorization"));
    if (!user) {
      return new Response(null, { status: 401 });
    }
    const mine = state.devices.filter(
      (device) => device.userId === user.sub && device.organization === user.organizationId,
    );
    const path = new URL(url).pathname;
    if (path === "/v1/push/web-push/public-key") {
      return Response.json(state.key);
    }
    if (path === "/v1/push/devices" && request.method === "GET") {
      return Response.json(mine);
    }
    if (path === "/v1/push/devices" && request.method === "POST") {
      const body = await request.json();
      state.registrations.push(body);
      const token = body.subscription.endpoint;
      if (!mine.some((device) => device.token === token)) {
        state.devices.push({
          id: randomUUID(),
          token,
          platform: body.platform,
          app: "consumer",
          userId: user.sub,
          organization: user.organizationId,
        });
      }
      return noContent();
    }
    if (path === "/v1/push/send" && request.method === "POST") {
      state.queue = { message: await request.json(), targets: mine };
      return noContent();
    }
    if (request.method === "DELETE") {
      const device = mine.find((item) => path === `/v1/push/devices/${item.id}`);
      if (device) {
        if (state.failDelete) {
          return new Response(null, { status: 503 });
        }
        state.devices = state.devices.filter((item) => item !== device);
        return noContent();
      }
    }
    return new Response(null, { status: 404 });
  };
}

export async function startHost(test) {
  const [{ module: sdk }, consumer, worker] = await Promise.all([
    runnerImport("@bc-solutions-coder/sdk/server", vite),
    bundle("consumer.mjs"),
    bundle("worker.mjs"),
  ]);
  const server = createServer();
  const ephemeralPort = 0;
  server.listen(ephemeralPort, "127.0.0.1");
  await once(server, "listening");
  test.after(() => {
    server.close();
    server.closeAllConnections();
  });
  const origin = `http://127.0.0.1:${server.address().port}`;
  const state = { key: signingKey(), devices: [], registrations: [], logouts: [] };
  const sessions = new Map();
  const bff = sdk.createWallowBffServer({
    env: {},
    fetch: upstream(state, sessions),
    config: {
      issuer: origin,
      clientId: "consumer",
      clientSecret: randomUUID(),
      redirectUri: `${origin}/bff/callback`,
      postLogoutRedirectUri: `${origin}/done`,
      scopes: ["openid"],
      apiBaseUrl: origin,
      cookieName: "consumer",
      cookiePassword: randomUUID(),
      sessionTtlSeconds: 3600,
      cookieSecure: false,
    },
  });

  async function route(request) {
    const path = new URL(request.url).pathname;
    if (path.startsWith("/api/")) {
      return bff.handleApi(request);
    }
    if (path === "/bff/logout") {
      state.logouts.push([...state.devices]);
    }
    if (path.startsWith("/bff/")) {
      return bff.handleBff(request);
    }
    if (path === "/.well-known/openid-configuration") {
      return Response.json({ issuer: origin, end_session_endpoint: `${origin}/done` });
    }
    if (path === "/login/alice" || path === "/login/bob") {
      if (await sdk.readSession(request, bff.config, bff.store)) {
        return new Response("Log out before switching accounts", { status: 409 });
      }
      const user = { sub: path.slice("/login/".length), organizationId: "one" };
      const accessToken = randomUUID();
      const csrfToken = randomUUID();
      sessions.set(`Bearer ${accessToken}`, user);
      const headers = new Headers({ location: "/app/" });
      const hourMs = 3_600_000;
      await sdk.writeSession(headers, bff.config, bff.store, {
        user,
        accessToken,
        csrfToken,
        sessionId: randomUUID(),
        expiresAt: Date.now() + hourMs,
        version: 1,
      });
      headers.append("set-cookie", `consumer-csrf=${csrfToken}; Path=/; SameSite=Lax`);
      return new Response(null, { status: 302, headers });
    }
    if (path === "/consumer.js" || path === "/worker.js") {
      return new Response(path === "/consumer.js" ? consumer : worker, {
        headers: { "content-type": "text/javascript" },
      });
    }
    if (path.startsWith("/app/")) {
      return new Response(html, { headers: { "content-type": "text/html" } });
    }
    if (path === "/done") {
      return new Response("Logged out");
    }
    return new Response(null, { status: 404 });
  }

  server.on("request", async (input, output) => {
    const request = new Request(origin + input.url, {
      method: input.method,
      headers: input.headers,
      duplex: "half",
      body: input.method === "GET" || input.method === "HEAD" ? null : input,
    });
    const response = await route(request);
    output.writeHead(response.status, {
      ...Object.fromEntries(response.headers),
      "set-cookie": response.headers.getSetCookie(),
    });
    output.end(new Uint8Array(await response.arrayBuffer()));
  });
  return { origin, state };
}
