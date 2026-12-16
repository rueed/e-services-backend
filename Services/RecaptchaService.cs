using System.Text.Json;
using System.Text.Json.Serialization;

namespace PerformanceApi.Services;

public class RecaptchaService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<RecaptchaService> _logger;

    public RecaptchaService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<RecaptchaService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<bool> VerifyAsync(string? recaptchaToken)
    {
        if (string.IsNullOrWhiteSpace(recaptchaToken))
        {
            return false;
        }

        var secretKey = _configuration["Recaptcha:SecretKey"];

        if (string.IsNullOrWhiteSpace(secretKey))
        {
            _logger.LogError("Password setup reCAPTCHA secret is missing.");
            return false;
        }

        var formData = new Dictionary<string, string>
        {
            { "secret", secretKey },
            { "response", recaptchaToken }
        };

        using var content = new FormUrlEncodedContent(formData);

        try
        {
            using var response = await _httpClient.PostAsync(
                "https://www.google.com/recaptcha/api/siteverify",
                content);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Password setup reCAPTCHA returned HTTP {StatusCode}.", (int)response.StatusCode);
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<RecaptchaVerificationResponse>();
            return result?.Success == true;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger.LogWarning("Password setup reCAPTCHA verification failed with {ErrorType}.", exception.GetType().Name);
            return false;
        }
    }

    private sealed class RecaptchaVerificationResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }
    }
}
