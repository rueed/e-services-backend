using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.DTOs.Services;

public record AvailabilityRequest(
    [Required, MaxLength(100)] string ServiceName,
    [Required] bool? IsEnabled
);
