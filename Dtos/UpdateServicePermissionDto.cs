using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public class UpdateServicePermissionDto
{
    [Required]
    public string Service { get; set; } = string.Empty;

    public bool IsAllowed { get; set; }
}
