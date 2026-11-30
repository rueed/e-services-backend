namespace PerformanceApi.Models;

public class ServicesPermission
{
    public int Id { get; set; }

    public string EmployeeCode { get; set; } = string.Empty;

    public string Service { get; set; } = string.Empty;

    public bool IsAllowed { get; set; } = true;

    public User? User { get; set; }
}
