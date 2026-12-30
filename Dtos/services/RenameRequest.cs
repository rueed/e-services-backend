using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.DTOs.Services;

public record RenameRequest(
    [Required, MaxLength(100)] string DisplayName
);
