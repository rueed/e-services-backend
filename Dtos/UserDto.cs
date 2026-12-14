namespace PerformanceApi.Dtos;

public class UserDto
{
    public int Id { get; set; }

    public string EmployeeCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;

    public int DepartmentId { get; set; }

    public string? ManagerCode { get; set; }
    public string? ProjectManagerCode { get; set; }
    public string? ManagerName { get; set; }
    public string? ManagerEmail { get; set; }

    public bool IsActive { get; set; }
    public bool IsManager { get; set; }
    public bool IsProjectManager { get; set; }

    public string Role { get; set; } = "Employee";
}

