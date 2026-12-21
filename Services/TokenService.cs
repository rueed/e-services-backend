using System.Security.Claims;
using System.Text;
using System.Globalization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PerformanceApi.Models;

namespace PerformanceApi.Services;

public class TokenService
{
    public const string TokenVersionClaim = "tokenVersion";
    public const string BrowserGroupClaim = "browserGroupId";

    private readonly IConfiguration _config;

    public TokenService(IConfiguration config)
    {
        _config = config;
    }

    public (string Token, Guid SessionId, DateTime ExpiresAt) CreateToken(User user, string? role,
        Guid browserGroupId, DateTime expires)
    {
        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));

        var sessionId = Guid.NewGuid();
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("jti", sessionId.ToString()),
            new Claim(BrowserGroupClaim, browserGroupId.ToString()),
            new Claim("userId", user.Id.ToString()),
            new Claim("departmentId", user.DepartmentId.ToString()),
            new Claim(TokenVersionClaim, user.TokenVersion.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer32)
        });
        if (role != null)
            identity.AddClaim(new Claim("role", role));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = identity,

            Expires = expires,

            Issuer = _config["Jwt:Issuer"],

            Audience = _config["Jwt:Audience"],

            SigningCredentials = new SigningCredentials(
                key,
                SecurityAlgorithms.HmacSha256)
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), sessionId, expires);
    }
}
