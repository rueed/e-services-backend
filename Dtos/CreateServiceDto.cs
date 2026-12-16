using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public sealed class CreateServiceDto
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;
}
