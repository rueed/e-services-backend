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
        var smtpHost = _configuration["EmailSettings:SmtpHost"];
        var senderEmail = _configuration["EmailSettings:SenderEmail"];
        var appPassword = _configuration["EmailSettings:AppPassword"];

        if (string.IsNullOrWhiteSpace(smtpHost) ||
            string.IsNullOrWhiteSpace(senderEmail) ||
            string.IsNullOrWhiteSpace(appPassword) ||
            !int.TryParse(_configuration["EmailSettings:SmtpPort"], out int smtpPort) ||
            smtpPort is < 1 or > 65535)
        {
            _logger.LogError("Password setup SMTP configuration is missing or invalid for record {TokenId}.", tokenId);
            return;
        }

        if (!MailboxAddress.TryParse(senderEmail, out var sender) ||
            !MailboxAddress.TryParse(receiverEmail, out var recipient))
        {
            _logger.LogError("Password setup SMTP envelope contains an invalid address for record {TokenId}.", tokenId);
            return;
        }

        var message = new MimeMessage();

        message.From.Add(
            new MailboxAddress("E-Services", sender.Address));

        message.To.Add(recipient);

        message.Subject = "E-Services - Password Verification Code";

        message.Body = new TextPart("plain")
        {
            Text = $"""
                Welcome to E-Services!

                Your password verification code is: {otp}

                This code will expire in 5 minutes.

                If you did not request this code,
                please ignore this email.

                E-Services Team
                """
        };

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
            _logger.LogInformation("SMTP accepted password setup OTP record {TokenId}.", tokenId);
            stage = "disconnect after message acceptance";
            await smtpClient.DisconnectAsync(true, cancellationToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogDebug("Password setup SMTP was interrupted by shutdown for record {TokenId}.", tokenId);
        }
        catch (Exception exception)
        {
            // SMTP exception messages can contain addresses or server responses.
            var statusCode = (exception as SmtpCommandException)?.StatusCode;
            var socketCode = (exception.GetBaseException() as System.Net.Sockets.SocketException)?.SocketErrorCode;
            _logger.LogWarning(
                "Password setup SMTP failed for record {TokenId} during {Stage}. Error type: {ErrorType}. SMTP status: {SmtpStatus}. Socket status: {SocketStatus}. Deadline exceeded: {DeadlineExceeded}.",
                tokenId, stage, exception.GetType().Name, statusCode, socketCode, deadline.IsCancellationRequested);
        }
    }
}
