# External Authentication Providers Setup

This guide explains how to configure external identity providers (Google, GitHub, Microsoft, Apple) for social login in Wallow.

## Overview

Wallow supports sign-in via external identity providers alongside traditional email/password authentication. When configured, social login buttons appear on the Login and Register pages. Providers that are not configured are automatically hidden from the UI.

The provider verifies a user for Wallow. Wallow then handles the local account
and issues its own OIDC tokens to the relying party. For that separate client
registration, see [Connect an external app](external-app.md).

## How It Works

1. The Auth app starts a browser navigation to
   `GET /v1/identity/auth/external-login` with a configured provider name
   and allowed return URL. `AccountController.ExternalLogin` challenges
   the provider and carries the local callback and any client context in
   authentication properties.
2. The provider returns the browser to a **middleware callback** such as
   `/signin-google`. The provider handler creates the external sign-in
   cookie and redirects to `/v1/identity/auth/external-login-callback`.
   Only the first URL belongs in the provider console.
3. `AccountController.ExternalLoginCallback` checks the external login
   information and return destination. Existing links may lead to an MFA
   challenge. Automatic linking by email requires the provider’s verified
   email claim and a matching local account.
4. For registration, Wallow protects the pending details in an
   `ExternalLoginState` cookie for ten minutes and redirects to
   `/accept-terms`. `complete-external-registration` requires the state
   and accepted terms. Unverified provider emails require verification.

## Provider Setup

Create an OAuth application in the provider console. Check the
[redirect routes](#redirect-uris) before registering any URL. The examples
assume the challenge and callback share a public host with no path prefix.

### Google

1. Go to [Google Cloud Console > Credentials](https://console.cloud.google.com/apis/credentials)
2. Create a new project (or select existing)
3. Click **Create Credentials > OAuth client ID**
4. Application type: **Web application**
5. Add authorized redirect URI: `https://<your-domain>/signin-google`
6. Copy the **Client ID** and **Client Secret**

**Configuration:**
```json
{
  "Authentication": {
    "Google": {
      "ClientId": "your-client-id.apps.googleusercontent.com",
      "ClientSecret": "GOCSPX-your-client-secret"
    }
  }
}
```

### GitHub

1. Go to [GitHub > Settings > Developer settings > OAuth Apps](https://github.com/settings/developers)
2. Click **New OAuth App**
3. Set **Authorization callback URL**: `https://<your-domain>/signin-github`
4. Copy the **Client ID** and generate a **Client Secret**

**Configuration:**
```json
{
  "Authentication": {
    "GitHub": {
      "ClientId": "your-client-id",
      "ClientSecret": "your-client-secret"
    }
  }
}
```

### Microsoft (Azure AD / Entra ID)

1. Go to [Azure Portal > App registrations](https://portal.azure.com/#blade/Microsoft_AAD_RegisteredApps/ApplicationsListBlade)
2. Click **New registration**
3. Supported account types: choose based on your needs (personal, work, or both)
4. Add redirect URI (Web): `https://<your-domain>/signin-microsoft`
5. Go to **Certificates & secrets > New client secret**
6. Copy the **Application (client) ID** and the **secret value**

**Configuration:**
```json
{
  "Authentication": {
    "Microsoft": {
      "ClientId": "your-application-id",
      "ClientSecret": "your-client-secret"
    }
  }
}
```

### Apple

Apple Sign In requires an Apple Developer Program membership.

1. Go to [Apple Developer > Certificates, Identifiers & Profiles](https://developer.apple.com/account/resources)
2. Register an **App ID** with "Sign In with Apple" capability
3. Register a **Services ID** (this is your `ServiceId` / `ClientId`)
   - Add your domain and return URL: `https://<your-domain>/signin-apple`
4. Create a **Key** with "Sign In with Apple" enabled
   - Download the `.p8` key file (you only get one download)
   - Note the **Key ID**
5. Your **Team ID** is shown in the top-right of the developer portal

**Configuration:**
```json
{
  "Authentication": {
    "Apple": {
      "ServiceId": "com.yourcompany.yourapp",
      "TeamId": "YOUR_TEAM_ID",
      "KeyId": "YOUR_KEY_ID"
    }
  }
}
```

> **Note:** The Apple `.p8` private key file must be accessible to the application at runtime for client secret generation. See the [AspNet.Security.OAuth.Apple](https://github.com/aspnet-contrib/AspNet.Security.OAuth.Providers/tree/dev/src/AspNet.Security.OAuth.Apple) documentation for key file configuration options.

## Configuration Methods

### User Secrets (Local Development)

```bash
dotnet user-secrets set "Authentication:Google:ClientId" "your-client-id" --project api/src/Wallow.Api
dotnet user-secrets set "Authentication:Google:ClientSecret" "your-secret" --project api/src/Wallow.Api
```

### Environment Variables (Production)

```bash
export Authentication__Google__ClientId="your-client-id"
export Authentication__Google__ClientSecret="your-secret"
```

## How Provider Visibility Works

`IdentityInfrastructureExtensions.cs` registers a scheme when its `ClientId`
is nonempty (`ServiceId` for Apple). Login and Register use
`GET /v1/identity/auth/external-providers` to discover schemes. A visible
button does not confirm that credentials, callback routing or signing keys
work. Verify the redirect and callback with a test account.

## Configuration Reference

| Provider | Required Keys | Optional |
|----------|--------------|----------|
| Google | `ClientId`, `ClientSecret` | -- |
| GitHub | `ClientId`, `ClientSecret` | -- |
| Microsoft | `ClientId`, `ClientSecret` | -- |
| Apple | `ServiceId`, `TeamId`, `KeyId` | -- |

## Redirect URIs

Register the exact public `redirect_uri` emitted during the provider
challenge, including scheme, host, port and any public base path. Check
forwarded headers at the ingress. Route the callback to the API’s provider
middleware and preserve correlation and external cookies through the
subsequent controller redirect. The Auth app’s default passthrough routes
cover `/v1`, `/connect` and `/.well-known`. If the callback lands on Auth,
ensure your ingress also routes the corresponding sign-in path to the API.

| Provider | Redirect URI Path |
|----------|------------------|
| Google | `/signin-google` |
| GitHub | `/signin-github` |
| Microsoft | `/signin-microsoft` |
| Apple | `/signin-apple` |

For example, `http://localhost:5001/signin-google` applies only to a direct
API challenge that emits this exact URL. Local Auth normally runs on port
`3002`. Check the actual redirect before testing. Some providers require HTTPS.

## Troubleshooting

| Issue | Cause | Fix |
|-------|-------|-----|
| Button not showing | Provider credentials missing or empty | Check the registered identifier and external-providers response |
| "external_login_failed" error | Redirect URI mismatch | Compare the provider registration to the challenge’s redirect URI and verify callback routing |
| "external_login_failed" error | Client secret expired/rotated | Regenerate and update the secret |
| Apple sign-in fails | `.p8` key not accessible | Ensure key file path is correct and readable |
| No email claim returned | Provider privacy settings | Some providers allow users to hide email; GitHub requires `user:email` scope (already configured) |
