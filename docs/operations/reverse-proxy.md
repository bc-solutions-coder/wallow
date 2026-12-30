# Reverse Proxy Deployment

The [production installer](deployment.md#2-routing-topologies) selects
Caddy (`direct`), a Newt tunnel (`pangolin`) or your host ingress (`external`).
The API, auth and web services use HTTP on their private bridge. Their host
ports remain bound to loopback in all three modes. Terminate public TLS at
the trusted ingress.

For tracing, [follow the request through the actual proxies](request-correlation.md#finding-the-trace-in-grafana).
Route the same-origin browser relay to the app. Keep OTLP, Faro ingestion,
administration and storage endpoints private. A direct API request and a
Web BFF request have different parents. Verify the socket peer before setting
`WALLOW_OTLP_TRUSTED_PROXIES`. See [collector modes](deployment.md#choose-an-observability-mode).

## 1. Routing Overview

### Path-based routing (default)

Route incoming requests to each service based on path prefix. All services expose HTTP on port
`8080` inside the container network:

| Public path | Internal target    | Prefix handling                                                                                                            |
| ----------- | ------------------ | ---------------------------------------------------------------------------------------------------------------------------- |
| `/api/*`    | `wallow-api:8080`  | Forward the full path. The API strips `/api` itself via `PathBase=/api`. **Do not** strip in the proxy.                    |
| `/auth/*`   | `wallow-auth:8080` | Forward the full path. The auth app is **built** with `AUTH_BASE_PATH=/auth` and serves under it. **Do not** strip either. |
| `/*`        | `wallow-web:8080`  | The Node web app serves at root (catch-all).                                                                               |

The API rebases the path at runtime. The auth app serves the base path
selected at build time. Match both the exact prefix and its descendants
before the web fallback.

The active direct-mode default is
[docker/caddy/Caddyfile.production](https://github.com/bc-solutions-coder/wallow/blob/main/docker/caddy/Caddyfile.production).
`Caddyfile.example` is an annotated HTTP-only alternative. Set the HTTPS
site and remove `auto_https off` before pointing `CADDYFILE_HOST_PATH` in
`docker/.env.production` at a customized copy.

**Dashboard API routing.** The [web BFF](https://github.com/bc-solutions-coder/wallow/blob/main/apps/wallow-web/src/app/routes/api/$.ts)
also handles `/api/*`. Under the default Caddy path rule those browser requests
reach the API directly and bypass the BFF's token handling. A passing web
health check cannot detect this. To keep both entry points available, route
the whole web host to web and give the API its own origin as below.

### Subdomain routing

Set **both** `API_PATH_BASE=` and `AUTH_BASE_PATH=` (empty) in `.env.production` and route by
host instead:

| Public host          | Internal target    | Notes                                            |
| -------------------- | ------------------ | ------------------------------------------------ |
| `api.example.com/*`  | `wallow-api:8080`  | API serves at subdomain root (`PathBase` empty). |
| `auth.example.com/*` | `wallow-auth:8080` | Node auth app serves at root.                    |
| `example.com/*`      | `wallow-web:8080`  | Node web app serves at root.                     |

With subdomains, align `API_PUBLIC_URL` / `AUTH_PUBLIC_URL` (and `COOKIE_DOMAIN`) to the
subdomains.

---

## 2. Required Configuration Per Service

Set these inputs in `docker/.env.production`. The
[production Compose file](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.production.yml)
translates them to process settings. A new name added only to the environment
file does not reach a container automatically.

| Compose input | Example for one host | Consumer |
| --- | --- | --- |
| `API_PATH_BASE` | `/api` | API `PathBase` at runtime |
| `AUTH_BASE_PATH` | `/auth` | Selects prebuilt `wallow-auth-path` and its health path. An empty value selects `wallow-auth`. |
| `API_PUBLIC_URL` | `https://example.com/api` | API `ServiceUrls__ApiUrl` |
| `AUTH_PUBLIC_URL` | `https://example.com/auth` | API `OpenIddict__Issuer`, `ServiceUrls__AuthUrl` and `AuthUrl`. Web `OIDC_ISSUER` and `WALLOW_AUTH_URL`. |
| `WEB_PUBLIC_URL` | `https://example.com` | API `ServiceUrls__WebUrl`, auth `WALLOW_WEB_URL`, web redirects and Caddy site |
| `COOKIE_DOMAIN` | `example.com` | API `Authentication__CookieDomain` |
| `OIDC_CLIENT_ID` and `OIDC_CLIENT_SECRET` | `wallow-web-client` and a private secret | Web client and corresponding seeder secret |
| `BFF_COOKIE_PASSWORD` and optional `BFF_COOKIE_PASSWORDS` | Generated secrets | Web `COOKIE_PASSWORD` and `COOKIE_PASSWORDS` |
| `WALLOW_TRUSTED_PROXIES` | `private` on an isolated bridge | Both Node services |

For a single host use its DNS name as the identity cookie domain. For sibling
hosts needing a shared identity cookie, use a controlled parent such as
`.example.com`. A Domain attribute can include all descendant subdomains,
even with no leading dot. Never share it with untrusted hosts. The BFF's
own session cookie has [separate settings](../integrations/bff-pattern.md).

The auth service strips its build-time base path before proxying protocol
requests to `WALLOW_API_INTERNAL_URL`. Web uses `BFF_API_BASE_URL` for its
API calls. Both point to `http://wallow-api:8080`. Web reads discovery over
`OIDC_METADATA_URL=http://wallow-api:8080/.well-known/openid-configuration`
while checking the public issuer. Keep browser calls same-origin via the
appropriate frontend. See [browser access policy](../getting-started/configuration.md#why-there-is-no-cors-configuration).

## 3. TLS Termination

Forward the original allowed Host and scheme. Restrict bridge and loopback
access to trusted services. The shipped deployment permits private HTTP for
OIDC discovery via `OPENIDDICT_ALLOW_PLAIN_HTTP_ENDPOINTS=true`. Enforce
HTTPS at every public entry point.

## 4. Forwarded Headers

Outside Development the [API host](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Program.cs)
already enables `X-Forwarded-For` and `X-Forwarded-Proto` processing and
clears known proxy and network restrictions. **Anyone reaching Kestrel
directly could supply those headers.** Restrict the network first. Reject
unexpected public hosts and overwrite client-supplied forwarding headers at
the first trusted proxy. Preserve the intended Host directly. The explicit
API middleware does not select `X-Forwarded-Host`.

### Telling the Node apps which proxy to believe

The Node apps decide whether to accept client address and scheme information
from their immediate peer. Trusting unverified headers allows callers to
choose the address used in logs or rate limiting.

`WALLOW_TRUSTED_PROXIES` gates both `X-Forwarded-For` and
`X-Forwarded-Proto` for auth and web. Use a comma- or space-separated
list of addresses, CIDRs or the named groups `loopback`, `linklocal`,
`uniquelocal` and `private`. The last includes all three groups.
For example, `WALLOW_TRUSTED_PROXIES=10.42.0.7,10.42.0.8` trusts two
verified ingress addresses. Only trust ranges under your control.

A directly launched app without this setting trusts no proxy. Production
Compose defaults to `private` even for an empty input. On a shared network
narrow the setting to trusted peers. Check that the server-rendered origin
matches the browser's HTTPS origin and log ingestion accepts legitimate calls.

For a trusted peer, the apps walk the forwarded address chain from the right
until they reach a caller outside the trusted set. Caddy has its own trust
settings. If there is a proxy ahead of Caddy, configure `trusted_proxies`
only for verified upstreams that sanitize the chain. See
`docker/caddy/Caddyfile.example`.

## 5. Health Check Endpoints

| Service | Path-based routing | Subdomain routing |
| --- | --- | --- |
| API | `/api/health/ready` | `/health/ready` |
| Auth | `/auth/health` | `/health` |
| Web | `/health` | `/health` |

The Node probes check liveness. Also test discovery at the auth URL,
login, an authenticated browser API call and logout through the real ingress.

## 6. Proxy Configuration Examples

These examples show path-based routing on the private bridge. For a host
proxy replace the upstream names with the deployment's loopback endpoints
(default API `127.0.0.1:8080`, auth `127.0.0.1:8081`, web `127.0.0.1:8082`).
Set upload limits and timeouts for your workload. Use a separate default
server to reject other hostnames.

### nginx

```nginx
# In the http context
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name example.com;

    ssl_certificate     /etc/letsencrypt/live/example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/example.com/privkey.pem;

    # API — forward the full path (the app strips /api via PathBase).
    # The (/|$) regex keeps the match on a segment boundary, so /apidocs falls
    # through to the web app instead of being routed here.
    location ~ ^/api(/|$) {
        proxy_pass         http://wallow-api:8080;
        proxy_http_version 1.1;
        proxy_set_header   Upgrade           $http_upgrade;
        proxy_set_header   Connection        $connection_upgrade;
        proxy_set_header   Host              $host;
        proxy_set_header   X-Forwarded-For   $remote_addr;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Forwarded-Host  $host;
    }

    # Auth — also forwarded unstripped; the app is built with AUTH_BASE_PATH=/auth
    # and serves its HTML, assets, and passthrough routes under that prefix.
    location ~ ^/auth(/|$) {
        proxy_pass         http://wallow-auth:8080;
        proxy_http_version 1.1;
        proxy_set_header   Upgrade           $http_upgrade;
        proxy_set_header   Connection        $connection_upgrade;
        proxy_set_header   Host              $host;
        proxy_set_header   X-Forwarded-For   $remote_addr;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Forwarded-Host  $host;
    }

    # Web (catch-all) — must be last
    location / {
        proxy_pass         http://wallow-web:8080;
        proxy_http_version 1.1;
        proxy_set_header   Upgrade           $http_upgrade;
        proxy_set_header   Connection        $connection_upgrade;
        proxy_set_header   Host              $host;
        proxy_set_header   X-Forwarded-For   $remote_addr;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Forwarded-Host  $host;
    }
}

# Redirect HTTP to HTTPS
server {
    listen 80;
    server_name example.com;
    return 301 https://$host$request_uri;
}
```

### Caddy

```caddy
example.com {
	encode zstd gzip

	# API — forward the full path (PathBase=/api strips it inside the app)
	@api path /api /api/*
	handle @api {
		reverse_proxy wallow-api:8080
	}

	# Auth — also forwarded unstripped; the image is built with AUTH_BASE_PATH=/auth
	@auth path /auth /auth/*
	handle @auth {
		reverse_proxy wallow-auth:8080
	}

	# Web (catch-all)
	handle {
		reverse_proxy wallow-web:8080
	}

	# Caddy handles TLS automatically via Let's Encrypt
}
```

Caddy `handle` preserves the prefix. In nginx, `proxy_pass` without a URI
keeps the original path. Use segment boundaries so `/apidocs` and
`/authentication` continue to reach web. In both examples the path-based
`/api` route goes directly to the API.

## 7. Seeding the production client

Check the issuer against `AUTH_PUBLIC_URL` and all three web URLs against
the [production seed](deployment.md#the-production-seed-file). Coordinate
routing changes with the seed and OIDC client registration. See
[first boot](deployment.md#3-first-boot-sequence) for verification.
