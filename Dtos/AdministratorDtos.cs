using System.ComponentModel.DataAnnotations;

namespace PerformanceApi.Dtos;

public class AdministratorRoleDto
{
    private string _role = string.Empty;

    [Required, RegularExpression("^(Admin|SuperAdmin|ServicesAdmin)$",
        ErrorMessage = "Enter Admin, Super Admin, or Services Admin.")]
    public string Role
    {
        get => _role;
        set => _role = string.Concat((value ?? string.Empty).Where(character => !char.IsWhiteSpace(character)))
            .ToUpperInvariant() switch
        {
            "ADMIN" => "Admin",
            "SUPERADMIN" => "SuperAdmin",
            "SERVICESADMIN" => "ServicesAdmin",
            _ => value ?? string.Empty
        };
    }
}

public sealed class CreateAdministratorDto : AdministratorRoleDto
{
    [Required, MaxLength(50)]
    public string EmployeeCode { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(200)]
    public string Email { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int DepartmentId { get; set; }
}

public sealed class AdministratorStatusDto
{
    [Required]
    public bool? IsActive { get; set; }
}

public sealed record AdministratorDto(
    int Id, string EmployeeCode, string FullName, string Email, int DepartmentId,
    string Role, bool IsActive, bool HasPassword, bool IsProtected);
