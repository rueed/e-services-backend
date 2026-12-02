using Microsoft.EntityFrameworkCore;
using PerformanceApi.Data;

namespace TimeSheetSystem.Services;

public class EmployeeDirectory : IEmployeeDirectory
{
    private readonly AppDbContext _db;

    public EmployeeDirectory(AppDbContext db)
    {
        _db = db;
    }

    public async Task<List<int>> GetTeamEmployeeIds(int managerId)
    {
        var manager = await _db.Users
            .FirstOrDefaultAsync(u => u.Id == managerId && u.IsActive);

        if (manager == null)
        {
            return new List<int>();
        }

        return await _db.Users
            .Where(u => u.ManagerCode == manager.EmployeeCode
                     && u.IsActive
                     && u.Id != managerId)
            .Select(u => u.Id)
            .ToListAsync();
    }
}