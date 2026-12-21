namespace PerformanceApi.Models;

public sealed class ConfiguredService
{
    public bool IsEnabled { get; set; } = true;
    public bool Restricted { get; set; } = false;
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsDeleted { get; set; } = false;
}
