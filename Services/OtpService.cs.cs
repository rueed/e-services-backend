using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace PerformanceApi.Services;

public class OtpService
{
    private readonly byte[] _secretKey;

    public OtpService(IConfiguration configuration)
    {
        var secret = configuration["Otp:SecretKey"];

        if (string.IsNullOrWhiteSpace(secret) ||
            secret.Length < 32)
        {
            throw new InvalidOperationException(
                "OTP secret key must contain at least 32 characters.");
        }

        _secretKey = Encoding.UTF8.GetBytes(secret);
    }

    // Generate a secure 6-digit OTP.
    public string GenerateOtp()
    {
        return RandomNumberGenerator
            .GetInt32(0, 1_000_000)
            .ToString("D6", CultureInfo.InvariantCulture);
    }

    // Create a keyed hash for secure OTP storage.
    public string HashOtp(int userId, string email, string otp)
        => Hash(FormattableString.Invariant($"password-setup:{userId}:{otp}:{email}"));

    public string GenerateVerificationGrant() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public string HashVerificationGrant(int tokenId, int userId, string email, string grant)
        => Hash(FormattableString.Invariant($"password-setup-grant:{tokenId}:{userId}:{grant}:{email}"));

    public bool VerifyGrant(int tokenId, int userId, string email, string grant, string storedHash)
        => HashMatches(storedHash, HashVerificationGrant(tokenId, userId, email, grant));

    private string Hash(string value)
    {
        var hash = HMACSHA256.HashData(_secretKey, Encoding.UTF8.GetBytes(value));

        return Convert.ToHexString(hash);
    }

    // Verify the provided OTP without comparing strings directly.
    public bool VerifyOtp(
        int userId,
        string email,
        string otp,
        string storedHash)
    {
        if (string.IsNullOrWhiteSpace(otp) ||
            otp.Length != 6 ||
            !otp.All(char.IsAsciiDigit))
        {
            return false;
        }

        return HashMatches(storedHash, HashOtp(userId, email, otp));
    }

    private static bool HashMatches(string storedHash, string expectedHash)
    {
        byte[] actual;
        byte[] expected;

        try
        {
            actual = Convert.FromHexString(storedHash);
            expected = Convert.FromHexString(expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            actual,
            expected);
    }
}
