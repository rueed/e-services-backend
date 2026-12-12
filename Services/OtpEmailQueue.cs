using System.Threading.Channels;

namespace PerformanceApi.Services;

public sealed class OtpEmailQueue(EmailService emailService, ILogger<OtpEmailQueue> logger) : BackgroundService
{
    private sealed record Delivery(int TokenId, string Recipient, string Otp, DateTime ExpiresAt);

    // Reserve capacity before committing the OTP so a full queue does not start a cooldown.
    private readonly SemaphoreSlim _availableSlots = new(32);
    private readonly Channel<Delivery> _deliveries = Channel.CreateUnbounded<Delivery>(
        new UnboundedChannelOptions { SingleReader = true });

    internal bool TryReserveSlot() => _availableSlots.Wait(0);

    internal void ReleaseSlot() => _availableSlots.Release();

    internal void EnqueueReserved(int tokenId, string recipient, string otp, DateTime expiresAt) =>
        _deliveries.Writer.TryWrite(new Delivery(tokenId, recipient, otp, expiresAt));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var delivery in _deliveries.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (delivery.ExpiresAt <= DateTime.UtcNow)
                {
                    logger.LogWarning("Password setup OTP record {TokenId} expired in the email queue.", delivery.TokenId);
                    continue;
                }

                await emailService.SendOtpAsync(delivery.Recipient, delivery.Otp, delivery.TokenId, stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError("Password setup email worker failed for record {TokenId} with {ErrorType}.",
                    delivery.TokenId, exception.GetType().Name);
            }
            finally
            {
                ReleaseSlot();
            }
        }
    }
}
