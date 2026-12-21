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

        if (ActivityLogService.SessionId(User) is not Guid sessionId ||
            !long.TryParse(User.FindFirst("exp")?.Value, out var expiration))
            return Unauthorized();

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiration).UtcDateTime;
        // Hold the key range through the insert so simultaneous requests have one winner.
        var inserted = await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [RevokedSessions] ([SessionId], [UserId], [RevokedAt], [ExpiresAt])
            SELECT {sessionId}, {userId}, SYSUTCDATETIME(), {expiresAt}
            WHERE EXISTS (SELECT 1 FROM [Users] WHERE [Id] = {userId} AND [IsActive] = 1
                AND [IsDeleted] = 0 AND [TokenVersion] = {tokenVersion})
            AND NOT EXISTS (SELECT 1 FROM [RevokedSessions] WITH (UPDLOCK, HOLDLOCK)
                WHERE [SessionId] = {sessionId})
            """, cancellationToken);

        if (inserted != 1) return Unauthorized();

        await _activity.LogoutAsync(userId, sessionId);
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

        bool isProjectManager = await _db.Users.AnyAsync(u =>
            u.ProjectManagerCode == user.EmployeeCode && u.IsActive);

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
            ProjectManagerCode = user.ProjectManagerCode,
            ManagerName = user.ManagerName,
            ManagerEmail = user.ManagerEmail,

            IsActive = user.IsActive,
            IsManager = isManager,
            IsProjectManager = isProjectManager,

            Role = role
        };
    }
}
