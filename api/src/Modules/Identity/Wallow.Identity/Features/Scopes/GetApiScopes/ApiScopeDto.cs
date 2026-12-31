using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;

namespace Wallow.Identity.Application.DTOs;

public record ApiScopeDto(
    ApiScopeId Id,
    string Code,
    string DisplayName,
    string Category,
    string? Description,
    bool IsDefault,
    bool PlatformOnly)
{
    public static ApiScopeDto From(ApiScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return new ApiScopeDto(scope.Id, scope.Code, scope.DisplayName, scope.Category,
            scope.Description, scope.IsDefault, scope.PlatformOnly);
    }
}
