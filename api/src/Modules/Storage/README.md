# Storage Module

## Overview

The Storage module provides a unified file storage abstraction supporting multiple backends (local filesystem and S3-compatible services). It handles file uploads, metadata tracking, presigned URL generation, and virus scanning.

## Key Features

- **Multi-Backend Support**: Switch between local filesystem (development) and S3-compatible services (production) via configuration
- **Bucket Policies**: Per-bucket settings for access control, file size limits, allowed content types, and retention policies
- **Ownership**: Verified tenant, product and private subject control access to metadata and bytes
- **Presigned URLs**: Time-limited URLs for direct client access to storage without proxying through the API
- **Virus Scanning**: Optional ClamAV integration for uploaded file scanning (falls back to `NoOpFileScanner` when disabled)

## Architecture

Each upload operation has its own [vertical slice](../../../../docs/architecture/overview.md).
Start with [UploadFile](Wallow.Storage/Features/UploadFile) for multipart uploads.
Presigned uploads use [GetUploadPresignedUrl](Wallow.Storage/Features/GetUploadPresignedUrl)
and [CompletePresignedUpload](Wallow.Storage/Features/CompletePresignedUpload). Keep both key
formats stable. The shared upload command remains in Shared.Contracts for other callers.
[Providers](Wallow.Storage/Providers) and [Scanning](Wallow.Storage/Scanning) serve both paths.
The host preserves the previous Hangfire type name for queued orphan sweeps.
Use the settings service directly for resolved settings and overrides. For a paged
file list, keep the prefix filter and page bounds in the existing
[GetFilesByBucket](Wallow.Storage/Features/GetFilesByBucket) path. Keep the shared
`UploadFileCommand` routed to one handler.

When disabling Storage, drain uploads and in-flight sweeps first. The host removes the
`storage-orphaned-object-sweep` schedule. Already queued jobs still require a compatible
worker. Keep the job type, key format and signing contract stable. Drain old upload
writers before relying on the quota lock. A rollback must preserve that check on both
write paths.

**Database Schema**: `storage` (PostgreSQL)

## Domain Model

### StorageBucket (Entity)

The active tenant and optional product determine the bucket namespace. Two products
can each have a bucket called `reports`. A tenant-wide bucket occupies a separate
namespace. Product access requires the matching credential scope and live grant.

A private bucket belongs to its creator. Human accounts and machine registrations
use distinct subject types. A public bucket is shared within its authorized
partition. The access flag never grants anonymous file access. A file inherits its
bucket’s partition and private owner, even when the upload sets `isPublic`.
Compiled lookups, paged lists and prefix searches apply the same filters before
returning metadata. An inaccessible bucket or file returns 404.

The `ProductStorage` migration targets a fresh pre-release installation. Export
existing development files before reseeding. PostgreSQL checks the non-null
partition key against `product_id`, with a zero key reserved for tenant-wide rows.
A composite foreign key ties tenant, partition and owner to the parent bucket.
Moving an existing row or changing an existing object key is prohibited.

Key properties: `TenantId`, `ProductId`, `OwnerSubject`, `Name`, `Access` (Private/Public), `MaxFileSizeBytes`, `AllowedContentTypes`, `Retention` (RetentionPolicy), `Versioning`.

### StoredFile (Entity)

Metadata for a stored file. Actual bytes live in the storage backend. Tenant-scoped for isolation.

Key properties: `TenantId`, `ProductId`, `OwnerSubject`, `BucketId`, `FileName`, `ContentType`, `SizeBytes`, `StorageKey`, `Path`, `IsPublic`, `UploadedBy`, `Status` (FileStatus).

### FileStatus (Enum)

| Value | Description |
|-------|-------------|
| `PendingValidation` | Presigned upload reserved, awaiting upload completion and scanning |
| `Available` | File passed validation |
| `Rejected` | File failed validation |

### Value Objects

- **RetentionPolicy**: Defines file lifecycle rules with `Days` and `RetentionAction` (Delete or Archive)

### Enums

| Enum | Values |
|------|--------|
| `AccessLevel` | `Private`, `Public` |
| `StorageProvider` | `Local`, `S3` |
| `RetentionAction` | `Delete`, `Archive` |

## Commands and Queries

### Commands

| Command | Description |
|---------|-------------|
| `CreateBucketCommand` | Create a new storage bucket with policies |
| `DeleteBucketCommand` | Delete a bucket |
| `UploadFileCommand` | Upload a file to storage (the record lives in `Wallow.Shared.Contracts/Storage/Commands/`; only the handler and validator are in this module) |
| `DeleteFileCommand` | Delete a file from storage |
| `CompletePresignedUploadCommand` | Complete a presigned upload: verify the object exists, scan it, and mark the file `Available` or `Rejected` |

### Queries

| Query | Description |
|-------|-------------|
| `GetBucketByNameQuery` | Retrieve bucket by name |
| `GetFileByIdQuery` | Retrieve file metadata by ID |
| `GetFilesByBucketQuery` | List files in a bucket with optional path prefix |
| `GetPresignedUrlQuery` | Generate presigned download URL |
| `GetUploadPresignedUrlQuery` | Generate presigned upload URL |

## API Endpoints

The management endpoints below require authentication and use the `/v1/storage` prefix.

### Bucket Operations

| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/buckets` | Create a new bucket |
| `GET` | `/buckets/{name}` | Get bucket by name |
| `DELETE` | `/buckets/{name}?force=false` | Delete a bucket |

### File Operations

| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/upload` | Upload a file (multipart/form-data) |
| `GET` | `/files/{id}` | Get file metadata |
| `GET` | `/files/{id}/download` | Download file (redirects to presigned URL) |
| `DELETE` | `/files/{id}` | Delete a file |
| `GET` | `/files?bucket=x&path=y` | List files in bucket |

### Presigned URLs

| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/presigned-upload` | Get presigned URL for direct upload |
| `POST` | `/files/{id}/complete` | Complete a presigned upload (verify + scan + promote) |
| `GET` | `/files/{id}/presigned-url` | Get presigned URL for download |

### Settings

Served by `StorageSettingsController`, under the same `/v1/storage` prefix.

| Method | Endpoint | Description |
|--------|----------|-------------|
| `GET` | `/config` | Resolved settings for the current tenant and user |
| `GET`/`PUT`/`DELETE` | `/settings/tenant` | Tenant-scoped setting overrides |
| `GET`/`PUT`/`DELETE` | `/settings/user` | User-scoped setting overrides |

Multipart uploads validate the file bytes and sanitize the filename before storage.
For a presigned upload, PUT the bytes to the returned URL, then call
`POST /v1/storage/files/{id}/complete`. Completion verifies the object exists and scans
it. Repeated completion returns the final status. Unfinished uploads remain pending and
cannot be downloaded. The tenant quota counts available, pending and rejected bytes across all products
and private folders. Only the aggregate participates in upload admission.

The direct upload and presigned paths share `StoredFileRepository.TryAddWithinQuotaAsync`.
A direct upload checks capacity before scanning, then stages a unique object. Both paths
serialize final admission by tenant in PostgreSQL. If the staged upload loses that check,
Storage attempts to remove only that upload's uncommitted key. A failed cleanup logs
the failure type and still returns `Storage.QuotaExceeded`. The orphan sweep handles
unreferenced objects left by cleanup failures or uncertain commits. Provider operations
stay outside database retries.

Despite its name, `GetUploadPresignedUrlQuery` saves a pending reservation before signing.
A failed signature or expired URL leaves the reservation intact. Explicit deletion releases
the bytes. A late completion can still scan an uploaded object. The sweep protects referenced
keys in every tenant, including pending and rejected rows.

The authenticated download redirect and URL endpoint both dispatch `GetPresignedUrlQuery`.
The redirect returns 302. The signed local GET and PUT are separate streaming adapters.

## Storage Providers

### LocalStorageProvider

For development environments. Stores files on the local filesystem. Presigned URLs point at `LocalStorageController`'s key-addressed endpoints (`GET`/`PUT /v1/storage/local/files`), signed with a per-process HMAC over the method, key, and expiry — anonymous endpoints where the signature is the authorization, mirroring S3 semantics. An API restart invalidates outstanding URLs. The signed endpoints are excluded from OpenAPI and the SDK.

### S3StorageProvider

For production environments. Works with any S3-compatible service (AWS S3, Garage, MinIO, Cloudflare R2). Supports path-style addressing for self-hosted services and true presigned URL generation.

The orphan sweep lists the bucket resolved for the background context's primary region.
It does not iterate over all `RegionBuckets`.

Both providers implement `IStorageProvider` (defined in `Wallow.Shared.Contracts`).

## Storage Key Format

Files are stored with tenant isolation enforced via key prefixes:

```
tenant-{tenantId}/{bucket}/{path}/{fileId}{extension}
```

## Configuration

```json
{
  "Storage": {
    "Provider": "Local",
    "Local": {
      "BasePath": "/var/wallow/storage",
      "BaseUrl": "http://localhost:5001"
    },
    "S3": {
      "Endpoint": "http://garage:3900",
      "AccessKey": "YOUR_ACCESS_KEY",
      "SecretKey": "YOUR_SECRET_KEY",
      "BucketName": "wallow-files",
      "UsePathStyle": true,
      "Region": "us-east-1"
    }
  }
}
```

| Backend | Use Case | Configuration |
|---------|----------|---------------|
| Local filesystem | Development | `Provider: "Local"` |
| AWS S3 | Production (managed) | `Provider: "S3"` |
| Garage | Production (self-hosted) | `Provider: "S3"` + `UsePathStyle: true` |
| MinIO | Production (self-hosted) | `Provider: "S3"` + `UsePathStyle: true` |
| Cloudflare R2 | Production (no egress fees) | `Provider: "S3"` |

## Events

Other modules use published contracts such as `IStorageProvider` for immediate results.
Storage does not publish integration events.

## Dependencies

| Dependency | Purpose |
|------------|---------|
| `Wallow.Shared.Kernel` | Base classes, multi-tenancy, Result pattern |
| `Wallow.Shared.Contracts` | `IStorageProvider` interface, cross-module contracts |

## Testing

```bash
scripts/wallow-navigate.py http StorageDownload
scripts/wallow-navigate.py message UploadFileCommand
./scripts/run-tests.sh storage all
```

`StorageReservationTests` overlaps the two admission paths using PostgreSQL and local
storage. `LocalStorageControllerTests` checks the signed streams and invalid signatures.
The API integration suite owns host registration and module flags. See the
[messaging guide](../../../../docs/architecture/messaging.md) for receiver and rollback checks.

## EF Core Migrations

```bash
dotnet ef migrations add MigrationName \
    --project api/src/Modules/Storage/Wallow.Storage \
    --startup-project api/src/Wallow.Api \
    --context StorageDbContext
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)
