using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.DTOs.Services;

public record RestrictionRequest(
    [Required, MaxLength(100)] string ServiceName,
    [Required] bool? Restricted
);
