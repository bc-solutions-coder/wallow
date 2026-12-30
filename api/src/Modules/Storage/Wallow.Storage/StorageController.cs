using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Services;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wolverine;

namespace Wallow.Storage.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/storage")]
[Authorize]
[Tags("Storage")]
[Produces("application/json")]
public sealed partial class StorageController(IMessageBus bus, ITenantContext tenantContext, ICurrentUserService currentUserService) : ControllerBase
{
    private static BucketResponse ToBucketResponse(BucketDto dto) => new(
        dto.Id,
        dto.Name,
        dto.Description,
        dto.Access,
        dto.MaxFileSizeBytes,
        dto.AllowedContentTypes,
        dto.Retention is not null ? new RetentionPolicyResponse(dto.Retention.Days, dto.Retention.Action) : null,
        dto.Versioning,
        dto.CreatedAt);

    private static UploadResponse ToUploadResponse(UploadResult result) => new(
        result.FileId,
        result.FileName,
        result.SizeBytes,
        result.ContentType,
        result.UploadedAt);

    private static FileMetadataResponse ToFileMetadataResponse(StoredFileDto dto) => new(
        dto.Id,
        dto.BucketId,
        dto.FileName,
        dto.ContentType,
        dto.SizeBytes,
        dto.Path,
        dto.IsPublic,
        dto.UploadedBy,
        dto.UploadedAt);
}
