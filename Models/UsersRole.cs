namespace PerformanceApi.Models;

public class UsersRole
{
    public string EmployeeCode { get; set; } = string.Empty;

    public int RoleId { get; set; }

    public User? User { get; set; }

    public RoleEntity? Role { get; set; }
}