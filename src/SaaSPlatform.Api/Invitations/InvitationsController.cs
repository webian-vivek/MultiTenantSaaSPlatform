using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Api.Invitations;

public sealed record InviteRequest([Required, EmailAddress] string Email, [Required] string Role);

public sealed record InvitationResponse(Guid Id, string Email, string Role, DateTimeOffset ExpiresAt, bool Expired);

public sealed record InviteCreatedResponse(Guid Id, string Email, string Role, DateTimeOffset ExpiresAt, bool EmailSent);

[ApiController]
[Route("api/invitations")]
[Authorize(Policy = Policies.CanManageUsers)]
public class InvitationsController(InvitationService invitations, TimeProvider clock) : ControllerBase
{
    /// <summary>Invites someone by email. The email carries a one-time code, and the invitation expires after 7 days.</summary>
    [HttpPost]
    public async Task<IActionResult> Invite(InviteRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await invitations.InviteAsync(User.Role(), User.UserId(), request.Email, request.Role, ct);

        return result.Status switch
        {
            InviteStatus.Created => StatusCode(StatusCodes.Status201Created, new InviteCreatedResponse(
                result.Invitation!.Id, result.Invitation.Email, result.Invitation.Role, result.Invitation.ExpiresAt, result.EmailSent)),
            InviteStatus.UnknownRole => Problem("Unknown role.", statusCode: StatusCodes.Status400BadRequest),
            InviteStatus.OnlyOwnerCanInviteOwners => Problem("Only an Owner can invite another Owner.", statusCode: StatusCodes.Status403Forbidden),
            InviteStatus.EmailAlreadyRegistered => Problem("This email is already registered.", statusCode: StatusCodes.Status409Conflict),
            InviteStatus.AlreadyInvited => Problem("This email already has a pending invitation.", statusCode: StatusCodes.Status409Conflict),
            _ => Problem(
                $"Your {result.Usage!.Plan} plan allows {result.Usage.Limit.MaxUsers} users, including pending invitations. Upgrade to add more.",
                statusCode: StatusCodes.Status409Conflict),
        };
    }

    /// <summary>Invitations that have not been accepted yet, including expired ones (which are marked).</summary>
    [HttpGet]
    public async Task<IReadOnlyList<InvitationResponse>> List(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var open = await invitations.ListOpenAsync(ct);
        return open.Select(i => new InvitationResponse(i.Id, i.Email, i.Role, i.ExpiresAt, !i.IsPending(now))).ToList();
    }

    /// <summary>Cancels an invitation that has not been accepted. Its code stops working and its seat is freed.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct) =>
        await invitations.RevokeAsync(id, ct) ? NoContent() : NotFound();
}
