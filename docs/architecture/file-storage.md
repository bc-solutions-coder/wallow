# File Storage

This guide covers file management in Wallow through the Storage module.

## Overview

The **Storage** module provides a file storage abstraction supporting multiple backends. Files are stored with tenant isolation, bucket-based organization, presigned URL support, and optional virus scanning.

### Architecture

```
Client Applications
        │
        ▼
  Storage Module
  • StoredFile metadata
  • StorageBucket policies
  • Upload / Download / Delete
  • Presigned URLs
  • File scanning (optional)
        │
        ▼
   IStorageProvider
  ┌──────────┬──────────────┐
  ▼          ▼              ▼
Local     AWS S3         GarageHQ
Filesystem Cloudflare R2  (Self-hosted)
```

## IStorageProvider Interface

The core abstraction is defined in `api/src/Shared/Wallow.Shared.Contracts/Storage/IStorageProvider.cs`:

- `UploadAsync` — upload content, returns an ETag
- `DownloadAsync` — download content as a stream
- `DeleteAsync` — remove a file
- `ExistsAsync` — check if a file exists
- `ListAsync` — enumerate objects under a key prefix (`StorageObjectInfo`: key + last-modified)
- `GetPresignedUrlAsync` — generate a time-limited URL for direct access (upload or download)

### Implementations

- **`LocalStorageProvider`** (`api/src/Modules/Storage/Wallow.Storage.Infrastructure/Providers/LocalStorageProvider.cs`) — stores files on the local filesystem. Selected by `appsettings.Testing.json`.
- **`S3StorageProvider`** (`api/src/Modules/Storage/Wallow.Storage.Infrastructure/Providers/S3StorageProvider.cs`) — uses the AWS S3 client. Both Development and production select S3, with Garage in the bundled stacks.

## Configuration

Storage options are defined in `api/src/Modules/Storage/Wallow.Storage.Infrastructure/Configuration/StorageOptions.cs`.

### Provider Selection

```json
{
  "Storage": {
    "Provider": "Local",
    "Local": {
      "BasePath": "/var/wallow/storage",
      "BaseUrl": "http://localhost:5001"
    },
    "S3": {
      "Endpoint": "http://localhost:3900",
      "AccessKey": "...",
      "SecretKey": "...",
      "BucketName": "wallow-files",
      "UsePathStyle": true,
      "Region": "us-east-1"
    }
  }
}
```

Set `Provider` to `"Local"` or `"S3"`. The S3 options also support `RegionBuckets` — a dictionary of region-specific bucket overrides that falls back to `BucketName`.

### Garage and other S3-compatible stores

Production Compose sets `Storage__S3__Endpoint=http://garage:3900` and
`UsePathStyle=true` on the private bridge. `S3StorageProvider` asks the same
S3 client to sign direct URLs. Internet clients generally cannot resolve
`garage`. Verify uploads and downloads from the actual client network.
For public presigned access provision a client-reachable HTTPS S3 endpoint,
configure signing against that endpoint and verify the HTTP method, host,
path, expiry and browser access policy. Rewriting the signed host can break
the signature. Keep Garage admin and RPC listeners private.

### File Scanning (ClamAV)

Scanning is optional and disabled by default. ClamAV scans multipart files before storage and presigned uploads at completion. When disabled, `NoOpFileScanner` is used.

```json
{
  "Storage": {
    "ClamAv": {
      "Enabled": true,
      "Host": "localhost",
      "Port": 3310
    }
  }
}
```

Aspire starts ClamAV locally. With manual Compose, enable the
[optional profile](../getting-started/developer-guide.md#manual-compose).
The API's scanner setting is independent of the container.

When ClamAV is enabled, a health check is registered that verifies TCP connectivity to the ClamAV daemon. The scanning logic lives in `api/src/Modules/Storage/Wallow.Storage.Infrastructure/Scanning/ClamAvFileScanner.cs`, with `NoOpFileScanner` as the fallback at `api/src/Modules/Storage/Wallow.Storage.Infrastructure/Scanning/NoOpFileScanner.cs`.

### Size Limits

Kestrel's global request body limit is set to 1 MB in `Program.cs`. The storage upload endpoint overrides this to 100 MB via `[RequestSizeLimit(100 * 1024 * 1024)]`.

On top of that transport cap, both upload paths (multipart and presigned) enforce the tenant's storage settings before accepting a file:

| Setting key | Default | Enforced as |
|-------------|---------|-------------|
| `storage.max_upload_size_mb` | 50 | Maximum size of a single upload |
| `storage.allowed_file_types` | `*` (allow all) | Comma-separated extension allowlist, matched case-insensitively and ignoring leading dots |
| `storage.storage_quota_mb` | 1024 | Total bytes across all of the tenant's stored files, pending and rejected rows included |

`StorageLimitsProvider` resolves these from the **tenant-scope** setting overrides only — user-scope overrides are ignored so a user cannot raise their own limits. The bucket's own `MaxFileSizeBytes` and allowed content types still apply independently.

## API Endpoints

Check methods, parameters and response shapes in the [v1 OpenAPI contract](https://github.com/bc-solutions-coder/wallow/blob/main/packages/sdk/openapi/v1.json).
Storage endpoints require authorization, except the local presigned
endpoints below, where the URL's signature is itself the authorization. The base path is
`/v1/storage`.

> [!NOTE]
> Routes are served at `/v1/...`. The `/api` prefix only exists when a reverse proxy adds
> it via the opt-in PathBase (`api/src/Wallow.Api/Program.cs`).

| Method | Endpoint | Description |
|--------|----------|-------------|
| POST | `/v1/storage/buckets` | Create a storage bucket |
| GET | `/v1/storage/buckets/{name}` | Get bucket by name |
| DELETE | `/v1/storage/buckets/{name}` | Delete a bucket |
| POST | `/v1/storage/upload` | Upload a file (multipart) |
| GET | `/v1/storage/files/{id}` | Get file metadata |
| GET | `/v1/storage/files/{id}/download` | Download (redirects to presigned URL) |
| GET | `/v1/storage/files/{id}/presigned-url` | Get presigned download URL |
| DELETE | `/v1/storage/files/{id}` | Delete a file |
| GET | `/v1/storage/files?bucket=x&path=y` | List files in bucket (paginated) |
| POST | `/v1/storage/presigned-upload` | Get presigned upload URL |
| POST | `/v1/storage/files/{id}/complete` | Complete a presigned upload (verify + scan + promote) |
| GET | `/v1/storage/config` | Resolved storage settings for the current tenant and user |
| GET | `/v1/storage/settings/tenant` | List tenant-scope setting overrides (requires `StorageWrite`) |
| PUT | `/v1/storage/settings/tenant` | Upsert a tenant-scope setting (requires `StorageWrite`) |
| DELETE | `/v1/storage/settings/tenant?key=…` | Delete a tenant-scope setting (requires `StorageWrite`) |
| GET | `/v1/storage/settings/user` | List the caller's user-scope setting overrides |
| PUT | `/v1/storage/settings/user` | Upsert a user-scope setting for the caller |
| DELETE | `/v1/storage/settings/user?key=…` | Delete a user-scope setting for the caller |
| GET | `/v1/storage/local/files?key=…&expires=…&sig=…` | Serve a local presigned download (anonymous; HMAC-authorized) |
| PUT | `/v1/storage/local/files?key=…&expires=…&sig=…` | Accept a local presigned upload (anonymous; HMAC-authorized) |

The controller is at `api/src/Modules/Storage/Wallow.Storage.Api/Controllers/StorageController.cs`;
the settings endpoints live in `StorageSettingsController.cs` and the two local presigned
endpoints in `LocalStorageController.cs` beside it. They exist because
the local filesystem cannot answer presigned URLs the way an object store does: `LocalStorageProvider`
mints URLs against them, signed with a per-process HMAC over the HTTP method, storage key, and expiry
(GET for downloads, PUT for uploads). They are excluded from the OpenAPI document — clients receive
the complete URL as an opaque string, exactly as with S3, and cannot construct one themselves. A
restart of the API invalidates outstanding local URLs, since the signing key is per-process.

## Upload Patterns

### Server-Side Upload

Files uploaded through the API are processed by `UploadFileHandler`. The handler:

1. Validates bucket existence, content type, and file size
2. Sanitizes the filename
3. Scans the file via `IFileScanner` (ClamAV or no-op)
4. Uploads to the storage backend
5. Persists `StoredFile` metadata to PostgreSQL

### Direct Client Upload (Presigned URLs)

For large files, clients request a presigned upload URL via `POST /v1/storage/presigned-upload`, then upload directly to the storage backend, bypassing the API for the file transfer. The file record is created as `PendingValidation`; after the upload the client must call `POST /v1/storage/files/{id}/complete`, which verifies the object exists, scans it via `IFileScanner`, and marks the file `Available` (or `Rejected` if the scan finds a threat). A file that never completes stays `PendingValidation` and cannot be downloaded.

### Download

The download endpoint (`GET /v1/storage/files/{id}/download`) redirects the client to a presigned URL, offloading bandwidth from the API.

## Multi-Tenancy

### Tenant Isolation

All files are stored with tenant prefixes:

```
tenant-{tenantId}/{bucket}/{path}/{fileId}{extension}
```

`StoredFile` and `StorageBucket` implement `ITenantScoped`. `StorageDbContext`
applies the [tenant query filters](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure.Core/Persistence/TenantAwareDbContext.cs)
to EF queries. With a resolved tenant, the
[save interceptor](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Kernel/MultiTenancy/TenantSaveChangesInterceptor.cs)
sets tenant IDs on added rows and suppresses changes to that property on
modified rows. Object store access uses separate credentials. Treat each
presigned URL as a temporary bearer credential and keep it out of logs.

### Bucket Validation

Storage buckets (`api/src/Modules/Storage/Wallow.Storage.Domain/Entities/StorageBucket.cs`) enforce validation rules including allowed content types (with wildcard support like `image/*`) and maximum file size.

## Troubleshooting

- **Bucket missing.** Check the tenant's logical bucket and the physical
  S3 bucket selected for its region. Creating a logical bucket through the
  API does not provision an object store.
- **Garage refuses startup.** An existing named key with a different ID
  stops the [entrypoint](https://github.com/bc-solutions-coder/wallow/blob/main/docker/images/garage/entrypoint.sh).
  Verify the deployment, both Garage volumes and the original matching
  credentials. A matching ID alone does not verify the secret. Changing the
  name or regenerating credentials does not grant access to an existing bucket.
  See [recovery](../operations/deployment.md#updates-and-recovery).
- **Signed URL fails.** Check client reachability, clock skew, expiry and the
  exact signed URL. Local URLs also depend on the signing API process.
- **Scan failure.** Check scanner settings, reachability and definitions.
  Keep rejected and pending files isolated during investigation.

## Related Documentation

- [Module Creation](module-creation.md) — how the Storage module is structured
- [Messaging](messaging.md) — `UploadFileCommand`, the one command in `Shared.Contracts`
- [Configuration](../getting-started/configuration.md) — the `Storage:` settings referenced above
- [Authorization](authorization.md) — the permissions the storage endpoints require
