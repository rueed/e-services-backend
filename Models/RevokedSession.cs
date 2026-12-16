namespace PerformanceApi.Models;

public sealed class RevokedSession
{
    public Guid SessionId { get; set; }
    public int UserId { get; set; }
    public DateTime RevokedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
