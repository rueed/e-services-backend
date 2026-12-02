namespace TimeSheetSystem.Services
{
    public interface IEmployeeDirectory
    {
        // Returns the IDs of the employees who work under this manager
        Task<List<int>> GetTeamEmployeeIds(int managerId);
    }
}
