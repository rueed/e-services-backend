namespace PerformanceApi.Models;

public sealed class BrowserGroupSession
{
    public Guid SessionId { get; set; }
    public Guid BrowserGroupId { get; set; }
    public int UserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
