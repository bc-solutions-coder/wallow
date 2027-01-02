using System.ComponentModel.DataAnnotations;

namespace Wallow.Identity.Application.Interfaces;

public sealed record RosterMember(Guid UserId, string Email, string Role, IReadOnlyList<string> ProductRoles);
public sealed record MemberRole(string Role);
public sealed record InviteRecipient([EmailAddress] string Email, Guid? ProductId, string Role);
public sealed record ManagedInvitation(Guid Id, string Email, Guid? ProductId, string Role, string Status, DateTimeOffset ExpiresAt);
public sealed record EnrollmentMode(string Mode);
public sealed record EnrollmentResult(bool Pending);
public sealed record JoinApplicant(Guid UserId, string Email);
public sealed record JoinDecision(bool Approve);

public interface IAdmissionDirectory
{
    Task<IReadOnlyList<RosterMember>> MembersAsync(Guid actor, Guid tenantId, Guid? productId, string? query, CancellationToken ct);
    Task UpdateMemberAsync(Guid actor, Guid tenantId, Guid userId, MemberRole request, CancellationToken ct);
    Task RemoveMemberAsync(Guid actor, Guid tenantId, Guid userId, CancellationToken ct);
    Task GrantAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, string role, CancellationToken ct);
    Task RevokeAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, string role, CancellationToken ct);
    Task<IReadOnlyList<ManagedInvitation>> InvitationsAsync(Guid actor, Guid tenantId, Guid? productId, CancellationToken ct);
    Task<ManagedInvitation> InviteAsync(Guid actor, Guid tenantId, InviteRecipient request, CancellationToken ct);
    Task RevokeInvitationAsync(Guid actor, Guid tenantId, Guid invitationId, CancellationToken ct);
    Task SetEnrollmentAsync(Guid actor, Guid tenantId, Guid productId, EnrollmentMode request, CancellationToken ct);
    Task<EnrollmentResult> JoinAsync(Guid actor, Guid tenantId, Guid productId, CancellationToken ct);
    Task<IReadOnlyList<JoinApplicant>> ApplicantsAsync(Guid actor, Guid tenantId, Guid productId, CancellationToken ct);
    Task ReviewAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, JoinDecision request, CancellationToken ct);
}
