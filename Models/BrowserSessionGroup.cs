namespace PerformanceApi.Models;

public sealed class BrowserSessionGroup
{
    public Guid Id { get; set; }
    public byte[] SecretHash { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
