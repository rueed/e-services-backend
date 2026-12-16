using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace PerformanceApi.Dtos;

public class UpdateUserDto
{
    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string DisplayName { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Position { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int DepartmentId { get; set; }

    [MaxLength(50)]
    public string? ManagerCode { get; set; }

    public bool? IsActive { get; set; }

    private string? _role;

    public string? Role
    {
        get => _role;
        set
        {
            _role = value;
            HasRoleChange = true;
        }
    }

    [JsonIgnore]
    public bool HasRoleChange { get; private set; }
}