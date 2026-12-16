namespace PerformanceApi.Dtos;

public sealed record AdministratorDto(
    int Id, string EmployeeCode, string FullName, string Email, int DepartmentId,
    string Role, bool IsActive, bool HasPassword);
