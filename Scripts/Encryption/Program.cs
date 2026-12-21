using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using TimeSheetSystem.Exceptions;

using var rsa = RSA.Create(2048);
var csr = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using var ephemeral = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
using var cert = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
    ApplicationName = typeof(ApiHost).Assembly.FullName, EnvironmentName = "Production"
});
builder.Logging.ClearProviders();
builder.Configuration["Jwt:Key"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
builder.Configuration["Cors:TrustedOrigins:0"] = "https://localhost:5173";
builder.Configuration["ConnectionStrings:DefaultConnection"] = "Server=invalid;Connect Timeout=1";
builder.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0, o => o.UseHttps(cert)));
await using var app = ApiHost.Build(builder, services =>
{
    foreach (var worker in services.Where(s => s.ServiceType == typeof(IHostedService)).ToArray())
        services.Remove(worker);
});
app.MapGet("/api/test", (HttpContext c) => {
    c.Response.Cookies.Append("test", "ok", new CookieOptions { HttpOnly = true, Secure = true });
    c.Response.Headers["X-Session-Id"] = "selector";
    return Results.Created("/api/test", new { value = "private" });
});
app.MapGet("/api/empty", () => Results.NoContent());
app.MapGet("/api/file", () => Results.File("download"u8.ToArray(), "application/octet-stream", "test.txt"));
app.MapGet("/api/error", (HttpContext c) => { throw new BusinessException("test error"); });
app.MapGet("/api/partial", async (HttpContext c) => {
    await c.Response.WriteAsync("partial sensitive data");
    throw new InvalidOperationException("sensitive exception");
});
await app.StartAsync();
Console.WriteLine("READY " + app.Urls.Single() + " " + cert.GetCertHashString(HashAlgorithmName.SHA256));
await app.WaitForShutdownAsync();
