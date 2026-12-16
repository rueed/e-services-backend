using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public sealed class UpdateUserStatusDto
{
    [Required]
    public bool? IsActive { get; set; }
}
