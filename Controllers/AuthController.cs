using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly ActivityLogService _activity;
    private readonly AccountRoles _roles;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthController(AppDbContext db, TokenService tokens, AccountRoles roles, ActivityLogService activity)
    {
        _db = db;
        _tokens = tokens;
        _roles = roles;
        _activity = activity;
    }

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponseDto>> Login(LoginRequestDto request)
    {
        var submitted = DateTime.UtcNow;
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email.Trim());

        await _activity.LoginAttemptAsync(user, request.Email.Trim(), submitted);
        if (user == null || !user.IsActive || user.IsDeleted || string.IsNullOrEmpty(user.PasswordHash) ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            await _activity.LoginFailedAsync(user, request.Email.Trim());
            return Unauthorized("Invalid email or password");
        }

        var role = await GetRoleAsync(user);
        var issued = _tokens.CreateToken(user, role);
        var dto = await ToDtoAsync(user, role);
        await _activity.LoginSuccessAsync(user, issued.SessionId, issued.ExpiresAt);

        return Ok(new LoginResponseDto
        {
            Token = issued.Token,
            User = dto
        });
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!int.TryParse(User.FindFirst("userId")?.Value, out var userId) ||
            !int.TryParse(User.FindFirst(TokenService.TokenVersionClaim)?.Value, out var tokenVersion))
        {
            return Unauthorized();
        }

        var updated = await _db.Users
            .Where(user => user.Id == userId && user.IsActive && !user.IsDeleted && user.TokenVersion == tokenVersion)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.TokenVersion, user => user.TokenVersion + 1), cancellationToken);

        if (updated != 1) return Unauthorized();

        await _activity.LogoutAsync(userId, ActivityLogService.SessionId(User), tokenVersion);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me()
    {
        var id = User.FindFirst("userId")?.Value;

        if (!int.TryParse(id, out int userId))
        {
            return Unauthorized();
        }

        var user = await _db.Users.FindAsync(userId);

        if (user == null || !user.IsActive || user.IsDeleted)
        {
            return Unauthorized();
        }

        return Ok(await ToDtoAsync(user, await GetRoleAsync(user)));
    }

    private async Task<string?> GetRoleAsync(User user) =>
        await _roles.IsAdminAsync(user.EmployeeCode) ? AccountRoles.Admin : null;

    private async Task<UserDto> ToDtoAsync(User user, string? role)
    {

        bool isManager = await _db.Users.AnyAsync(u =>
            u.ManagerCode == user.EmployeeCode &&
            u.IsActive
        );

        return new UserDto
        {
            Id = user.Id,
            EmployeeCode = user.EmployeeCode,
            FullName = user.FullName,
            DisplayName = user.DisplayName,
            Email = user.Email,
            Position = user.Position,

            DepartmentId = user.DepartmentId,

            ManagerCode = user.ManagerCode,
            ManagerName = user.ManagerName,
            ManagerEmail = user.ManagerEmail,

            IsActive = user.IsActive,
            IsManager = isManager,

            Role = role
        };
    }
}
