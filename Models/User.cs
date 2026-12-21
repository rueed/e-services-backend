namespace PerformanceApi.Models;

public class User
{
    // Primary Key
    public int Id { get; set; }

    // Employee Information
    public string EmployeeCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;

    // Authentication
    public string? PasswordHash { get; set; }
    public int TokenVersion { get; set; }




    // Department
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }

    // Manager Information
    public string? ManagerCode { get; set; }
    public string? ProjectManagerCode { get; set; }
    public string? ManagerName { get; set; }
    public string? ManagerEmail { get; set; }


    // Account Status
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}
