namespace PerformanceApi.Services;

internal static class AuthCookie
{
    public const string BrowserGroupName = "__Host-EServices-Group";
    private const string SessionPrefix = "__Host-EServices-Session-";

    public static string SessionName(Guid sessionId) => SessionPrefix + sessionId.ToString("N");

    public static bool TrySessionId(string cookieName, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        return cookieName.StartsWith(SessionPrefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(cookieName[SessionPrefix.Length..], "N", out sessionId);
    }

    public static CookieOptions Options(DateTimeOffset? expires = null) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = expires
    };
}
