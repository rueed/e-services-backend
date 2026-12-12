using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public class RequestOtpDto
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;
}