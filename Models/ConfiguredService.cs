namespace PerformanceApi.Models;

public sealed class ConfiguredService
{
    public bool IsEnabled { get; set; } = true;
    public string Name { get; set; } = string.Empty;
}
