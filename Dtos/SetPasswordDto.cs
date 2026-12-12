using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public class SetPasswordDto
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    [RegularExpression(@"^[0-9A-F]{64}$")]
    public string VerificationGrant { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    public string Password { get; set; } = string.Empty;

    [Required]
    [Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required]
    public string RecaptchaToken { get; set; } = string.Empty;
}
