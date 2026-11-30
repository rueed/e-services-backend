namespace TimeSheetSystem.Services
{
    // TEMPORARY: replace with the real one that reads the employee database
    public class FakeEmployeeDirectory : IEmployeeDirectory
    {
        public Task<List<int>> GetTeamEmployeeIds(int managerId)
        {
            return Task.FromResult(new List<int> { 101, 102, 103, 104 });
        }
    }
}