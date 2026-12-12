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
    private readonly AccountRoles _roles;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthController(AppDbContext db, TokenService tokens, AccountRoles roles)
    {
        _db = db;
        _tokens = tokens;
        _roles = roles;
    }

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponseDto>> Login(LoginRequestDto request)
    {
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Email == request.Email.Trim());

        if (user == null || !user.IsActive)
        {
            return Unauthorized("Invalid email or password");
        }

        // Prevent login if the employee has not created a password yet.
        if (string.IsNullOrEmpty(user.PasswordHash))
        {
            return Unauthorized("Invalid email or password");
        }

        var result = _hasher.VerifyHashedPassword(
            user,
            user.PasswordHash,
            request.Password
        );

        if (result == PasswordVerificationResult.Failed)
        {
            return Unauthorized("Invalid email or password");
        }

        var role = await _roles.GetActiveRoleAsync(user.Id);
        if (role == null)
            return Unauthorized("Invalid email or password");

        return Ok(new LoginResponseDto
        {
            Token = _tokens.CreateToken(user, role),
            User = await ToDtoAsync(user, role)
        });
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

        if (user == null || !user.IsActive)
        {
            return Unauthorized();
        }

        var role = await _roles.GetActiveRoleAsync(user.Id);
        return role == null ? Unauthorized() : Ok(await ToDtoAsync(user, role));
    }

    private async Task<UserDto> ToDtoAsync(User user, string role)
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
