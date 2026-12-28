using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace PerformanceApi.Services;

public class EmailService
{
    private readonly IConfiguration _configuration;

    private readonly ILogger<EmailService> _logger;

    public EmailService(IConfiguration configuration, ILogger<EmailService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public Task SendOtpAsync(string receiverEmail, string otp) =>
        SendOtpAsync(receiverEmail, otp, null, CancellationToken.None);

    internal async Task SendOtpAsync(string receiverEmail, string otp, int? tokenId, CancellationToken stoppingToken)
    {
        await DeliverAsync(receiverEmail, "E-Services - Password Verification Code", $"""
            Welcome to E-Services!

            Your password verification code is: {otp}

            This code will expire in 5 minutes.

            If you did not request this code,
            please ignore this email.

            E-Services Team
            """, "Password setup", tokenId?.ToString(), stoppingToken);
    }

    // A notification email (Performance objectives / evaluations): plain text, plus an HTML
    // version when htmlBody is given (sent as multipart/alternative, so a client that can't
    // show HTML shows the text). Never throws for SMTP problems: returns a failure and logs
    // instead, so the caller's action is never affected by email delivery.
    public Task<EmailSendResult> SendAsync(string receiverEmail, string subject, string body, string purpose,
        CancellationToken stoppingToken = default, string? htmlBody = null) =>
        DeliverAsync(receiverEmail, subject, body, purpose, null, stoppingToken, htmlBody);

    // Shared SMTP delivery. Logs never contain addresses or server responses.
    private async Task<EmailSendResult> DeliverAsync(string receiverEmail, string subject, string body, string purpose,
        string? recordId, CancellationToken stoppingToken, string? htmlBody = null)
    {
        var smtpHost = _configuration["EmailSettings:SmtpHost"];
        var senderEmail = _configuration["EmailSettings:SenderEmail"];
        var appPassword = _configuration["EmailSettings:AppPassword"];

        if (string.IsNullOrWhiteSpace(smtpHost) ||
            string.IsNullOrWhiteSpace(senderEmail) ||
            string.IsNullOrWhiteSpace(appPassword) ||
            !int.TryParse(_configuration["EmailSettings:SmtpPort"], out int smtpPort) ||
            smtpPort is < 1 or > 65535)
        {
            _logger.LogError("{Purpose} SMTP configuration is missing or invalid for record {RecordId}.", purpose, recordId);
            return EmailSendResult.Failure("SMTP configuration is missing or invalid (EmailSettings).");
        }

        if (!MailboxAddress.TryParse(senderEmail, out var sender) ||
            !MailboxAddress.TryParse(receiverEmail, out var recipient))
        {
            _logger.LogError("{Purpose} SMTP envelope contains an invalid address for record {RecordId}.", purpose, recordId);
            return EmailSendResult.Failure("The sender or recipient address is not valid.");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("E-Services", sender.Address));
        message.To.Add(recipient);
        message.Subject = subject;
        message.Body = htmlBody == null
            ? new TextPart("plain") { Text = body }
            : new BodyBuilder { TextBody = body, HtmlBody = htmlBody }.ToMessageBody();

        using var smtpClient = new SmtpClient();

        smtpClient.Timeout = 20000;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var cancellationToken = deadline.Token;
        var socketOptions = smtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        var stage = smtpPort == 465 ? "implicit TLS connection" : "STARTTLS connection";
        try
        {
            await smtpClient.ConnectAsync(smtpHost, smtpPort, socketOptions, cancellationToken);
            stage = "authentication";
            await smtpClient.AuthenticateAsync(sender.Address, appPassword, cancellationToken);
            stage = "message submission";
            await smtpClient.SendAsync(message, cancellationToken);
            _logger.LogInformation("SMTP accepted {Purpose} email for record {RecordId}.", purpose, recordId);
            stage = "disconnect after message acceptance";
            await smtpClient.DisconnectAsync(true, cancellationToken);
            return EmailSendResult.Success;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogDebug("{Purpose} SMTP was interrupted by shutdown for record {RecordId}.", purpose, recordId);
            return EmailSendResult.Failure("Sending was interrupted because the server was shutting down.");
        }
        catch (Exception exception)
        {
            // SMTP exception messages can contain addresses or server responses.
            var statusCode = (exception as SmtpCommandException)?.StatusCode;
            var socketCode = (exception.GetBaseException() as System.Net.Sockets.SocketException)?.SocketErrorCode;
            _logger.LogWarning(
                "{Purpose} SMTP failed for record {RecordId} during {Stage}. Error type: {ErrorType}. SMTP status: {SmtpStatus}. Socket status: {SocketStatus}. Deadline exceeded: {DeadlineExceeded}.",
                purpose, recordId, stage, exception.GetType().Name, statusCode, socketCode, deadline.IsCancellationRequested);
            // the message was already accepted if only the disconnect failed
            if (stage == "disconnect after message acceptance") return EmailSendResult.Success;
            // safe summary only: no addresses or raw server responses
            return EmailSendResult.Failure(
                $"SMTP failed during {stage}: {exception.GetType().Name}" +
                (statusCode != null ? $", SMTP status {statusCode}" : "") +
                (socketCode != null ? $", socket {socketCode}" : "") +
                (deadline.IsCancellationRequested ? ", timed out" : "") + ".");
        }
    }
}

public sealed record EmailSendResult(bool Sent, string? Error)
{
    public static readonly EmailSendResult Success = new(true, null);
    public static EmailSendResult Failure(string error) => new(false, error);
}
