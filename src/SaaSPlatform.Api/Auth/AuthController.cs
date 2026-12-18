using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Api.Auth;

public sealed record SignupRequest(
    [Required, StringLength(Tenant.MaxNameLength)] string OrganisationName,
    [Required, EmailAddress] string Email,
    [Required] string Password);

public sealed record SignupResponse(Guid TenantId, string OrganisationName, string Slug, string Plan);

public sealed record AcceptInviteRequest([Required] string Token, [Required] string Password);

public sealed record AcceptInviteResponse(Guid TenantId, string Email, string Role);

public sealed record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record MeResponse(string UserId, string Email, string TenantId, IReadOnlyList<string> Roles);

[ApiController]
[Route("api/auth")]
public class AuthController(
    SignupService signup,
    InvitationService invitations,
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    JwtTokenService tokens) : ControllerBase
{
    /// <summary>Creates a new organisation on the Free plan, with the caller as its Owner. Then log in as usual.</summary>
    [AllowAnonymous]
    [HttpPost("signup")]
    public async Task<IActionResult> SignUp(SignupRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await signup.SignUpAsync(request.OrganisationName, request.Email, request.Password, ct);

        return result.Status switch
        {
            SignupStatus.Created => StatusCode(
                StatusCodes.Status201Created,
                new SignupResponse(result.Tenant!.Id, result.Tenant.Name, result.Tenant.Slug, result.Tenant.Plan.ToString())),
            SignupStatus.OrganisationNameTaken => Problem(
                "An organisation with this name already exists.", statusCode: StatusCodes.Status409Conflict),
            SignupStatus.EmailTaken => Problem(
                "This email is already registered.", statusCode: StatusCodes.Status409Conflict),
            _ => ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { ["password"] = [.. result.Errors ?? []] })),
        };
    }

    /// <summary>Turns an invitation code from the email into a user. Then log in as usual.</summary>
    [AllowAnonymous]
    [HttpPost("accept-invite")]
    public async Task<IActionResult> AcceptInvite(AcceptInviteRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await invitations.AcceptAsync(request.Token, request.Password, ct);

        return result.Status switch
        {
            AcceptStatus.Accepted => StatusCode(
                StatusCodes.Status201Created,
                new AcceptInviteResponse(result.Invitation!.TenantId, result.Invitation.Email, result.Invitation.Role)),
            AcceptStatus.EmailAlreadyRegistered => Problem("This email is already registered.", statusCode: StatusCodes.Status409Conflict),
            AcceptStatus.InvalidPassword => ValidationProblem(new ValidationProblemDetails(
                new Dictionary<string, string[]> { ["password"] = [.. result.Errors ?? []] })),
            _ => Problem("The invitation is not valid. It may have expired or already been used.", statusCode: StatusCodes.Status400BadRequest),
        };
    }

    /// <summary>Checks the email and password and returns a JWT. Five wrong passwords lock the account for 15 minutes.</summary>
    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Problem("Too many failed attempts. Try again later.", statusCode: StatusCodes.Status423Locked);
        }

        if (!result.Succeeded)
        {
            // Same answer for "no such user" and "wrong password", so the response doesn't reveal which emails exist.
            return Unauthorized();
        }

        var (token, expiresAt) = tokens.CreateToken(user, await users.GetRolesAsync(user));
        return new LoginResponse(token, expiresAt);
    }

    /// <summary>Who am I, and which tenant am I in? Reads everything from the token, without a database call.</summary>
    [HttpGet("me")]
    public MeResponse Me() => new(
        User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? string.Empty,
        User.FindFirstValue(JwtRegisteredClaimNames.Email) ?? string.Empty,
        User.FindFirstValue(JwtTokenService.TenantIdClaim) ?? string.Empty,
        User.FindAll(JwtTokenService.RoleClaim).Select(c => c.Value).ToList());
}
