using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;
using PerformanceApi.Dtos;
using PerformanceApi.Models;
using PerformanceApi.Services;

namespace PerformanceApi.Controllers;

[ApiController]
[Route("api/auth/password-setup")]
public class PasswordSetupController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly OtpService _otpService;
    private readonly OtpEmailQueue _emailQueue;
    private readonly RecaptchaService _recaptchaService;
    private readonly ILogger<PasswordSetupController> _logger;

    public PasswordSetupController(
        AppDbContext db,
        OtpService otpService,
        OtpEmailQueue emailQueue,
        RecaptchaService recaptchaService,
        ILogger<PasswordSetupController> logger)
    {
        _db = db;
        _otpService = otpService;
        _emailQueue = emailQueue;
        _recaptchaService = recaptchaService;
        _logger = logger;
    }

    [HttpPost("request-otp")]
    public async Task<IActionResult> RequestOtp(RequestOtpDto dto)
    {
        const string message =
            "If your account is eligible, a verification code will be sent to your email.";

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var user = await FindEligibleUserForUpdateAsync(dto.Email.Trim());
        if (user == null)
        {
            _logger.LogDebug("Password setup OTP request skipped because the account was ineligible.");
            return Ok(new { message });
        }

        var now = DateTime.UtcNow;

        var recentToken = await LatestTokenAsync(user.Id);

        if (recentToken != null &&
            recentToken.CreatedAt > now.AddSeconds(-60))
        {
            _logger.LogDebug("Password setup OTP request skipped during the cooldown for record {TokenId}.", recentToken.Id);
            return Ok(new { message });
        }

        if (!_emailQueue.TryReserveSlot())
        {
            _logger.LogWarning("Password setup OTP request skipped because the email queue was full.");
            return Ok(new { message });
        }

        try
        {
            var otp = _otpService.GenerateOtp();

            var token = new PasswordSetupToken
            {
                UserId = user.Id,
                OtpHash = _otpService.HashOtp(user.Id, user.Email, otp),
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(5),
                AttemptCount = 0,
                IsVerified = false
            };

            _db.PasswordSetupTokens.Add(token);

            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            _logger.LogDebug("Password setup OTP record {TokenId} was queued for email.", token.Id);
            _emailQueue.EnqueueReserved(token.Id, user.Email, otp, token.ExpiresAt);
        }
        catch
        {
            _emailQueue.ReleaseSlot();
            throw;
        }

        return Ok(new { message });
    }

    [HttpPost("verify-otp")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> VerifyOtp(VerifyOtpDto dto)
    {
        const string invalidCode = "Invalid or expired verification code.";
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var user = await FindEligibleUserForUpdateAsync(dto.Email.Trim());
        if (user == null)
        {
            return BadRequest(invalidCode);
        }

        var token = await LatestTokenAsync(user.Id);
        var now = DateTime.UtcNow;

        if (token == null ||
            token.IsVerified ||
            token.ConsumedAt != null ||
            token.ExpiresAt <= now ||
            token.AttemptCount >= 5)
        {
            return BadRequest(invalidCode);
        }

        if (!_otpService.VerifyOtp(user.Id, user.Email, dto.Otp, token.OtpHash))
        {
            token.AttemptCount++;
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return BadRequest(invalidCode);
        }

        var verificationGrant = _otpService.GenerateVerificationGrant();
        token.OtpHash = _otpService.HashVerificationGrant(token.Id, user.Id, user.Email, verificationGrant);
        token.IsVerified = true;
        token.VerifiedAt = now;
        token.ExpiresAt = now.AddMinutes(5);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return Ok(new
        {
            message = "Email verified successfully.",
            verificationGrant
        });
    }

    [HttpPost("set-password")]
    public async Task<IActionResult> SetPassword(SetPasswordDto dto)
    {
        bool isRecaptchaValid = await _recaptchaService.VerifyAsync(
            dto.RecaptchaToken
        );

        if (!isRecaptchaValid)
        {
            return BadRequest(new
            {
                message = "reCAPTCHA verification failed."
            });
        }

        const string invalidVerification = "OTP verification is required or has expired.";
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var user = await FindEligibleUserForUpdateAsync(dto.Email.Trim());
        if (user == null)
        {
            return BadRequest(new
            {
                message = invalidVerification
            });
        }

        var token = await LatestTokenAsync(user.Id);

        if (token == null ||
            !token.IsVerified ||
            token.VerifiedAt == null ||
            token.ConsumedAt != null ||
            token.ExpiresAt <= DateTime.UtcNow ||
            !_otpService.VerifyGrant(token.Id, user.Id, user.Email, dto.VerificationGrant, token.OtpHash))
        {
            return BadRequest(new
            {
                message = invalidVerification
            });
        }

        var passwordHasher = new PasswordHasher<User>();

        var passwordHash = passwordHasher.HashPassword(
            user,
            dto.Password
        );

        var now = DateTime.UtcNow;

        int claimedTokens = await _db.PasswordSetupTokens
            .Where(t =>
                t.Id == token.Id &&
                t.UserId == user.Id &&
                t.IsVerified &&
                t.VerifiedAt != null &&
                t.OtpHash == token.OtpHash &&
                t.ConsumedAt == null &&
                t.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.ConsumedAt, now));

        if (claimedTokens != 1)
        {
            await transaction.RollbackAsync();

            return BadRequest(new
            {
                message = invalidVerification
            });
        }

        // Only allow password setup if no password exists yet.
        int updatedUsers = await _db.Users
            .Where(u =>
                u.Id == user.Id &&
                u.IsActive && !u.IsDeleted &&
                (u.PasswordHash == null || u.PasswordHash == ""))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.PasswordHash, passwordHash));

        if (updatedUsers != 1)
        {
            await transaction.RollbackAsync();

            return BadRequest(new
            {
                message = invalidVerification
            });
        }

        await transaction.CommitAsync();

        return Ok(new
        {
            message = "Password created successfully. You can now log in."
        });
    }

    private Task<User?> FindEligibleUserForUpdateAsync(string email)
    {
        // Hold the update lock until the transaction ends so every setup action
        // for this employee reads and changes token state in the same order.
        return _db.Users
            .FromSqlInterpolated($"SELECT * FROM [Users] WITH (UPDLOCK) WHERE [Email] = {email}")
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.IsActive && (u.PasswordHash == null || u.PasswordHash == ""));
    }

    private Task<PasswordSetupToken?> LatestTokenAsync(int userId) =>
        _db.PasswordSetupTokens
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .FirstOrDefaultAsync();
}
