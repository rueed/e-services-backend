namespace PerformanceApi.Models;

public class PasswordSetupToken
{
    // Primary Key
    public int Id { get; set; }

    // Employee associated with this OTP
    public int UserId { get; set; }

    // Stores the OTP hash until verification, then stores the verification grant hash.
    public string OtpHash { get; set; } = string.Empty;

    // OTP expiration time (UTC)
    public DateTime ExpiresAt { get; set; }

    // Number of failed verification attempts
    public int AttemptCount { get; set; } = 0;

    // Whether OTP verification was successful
    public bool IsVerified { get; set; } = false;

    // OTP creation time (UTC)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Time when the OTP was verified
    public DateTime? VerifiedAt { get; set; }

    // Whether the token has already been used
    public DateTime? ConsumedAt { get; set; }

    // Relationship with the employee
    public User User { get; set; } = null!;
}
