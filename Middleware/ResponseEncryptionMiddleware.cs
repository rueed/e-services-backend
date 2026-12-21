using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace TimeSheetSystem.Middleware;

public sealed class ResponseEncryptionMiddleware(RequestDelegate next, ILogger<ResponseEncryptionMiddleware> logger)
{
    public const string KeyHeader = "X-Response-Key";

    // RFC 7516 compact serialization. Authenticate the encoded protected header verbatim.
    private static readonly string Protected = WebEncoders.Base64UrlEncode(
        """{"alg":"RSA-OAEP-256","enc":"A256GCM","cty":"application/json"}"""u8.ToArray());
    private static readonly byte[] Aad = Encoding.ASCII.GetBytes(Protected);

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!request.Path.StartsWithSegments("/api") || HttpMethods.IsOptions(request.Method))
        {
            await next(context);
            return;
        }

        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        using var recipient = RSA.Create();
        byte[] wrapped;
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            // Finish key establishment before any action can mutate state or issue cookies.
            try
            {
                var header = request.Headers[KeyHeader];
                if (header.Count != 1 || header[0] is not { Length: 392 } encoded)
                    throw new FormatException();
                var der = WebEncoders.Base64UrlDecode(encoded);
                recipient.ImportSubjectPublicKeyInfo(der, out var consumed);
                if (consumed != der.Length || recipient.KeySize != 2048 ||
                    !recipient.ExportParameters(false).Exponent!.AsSpan().SequenceEqual(new byte[] { 1, 0, 1 }) ||
                    WebEncoders.Base64UrlEncode(recipient.ExportSubjectPublicKeyInfo()) != encoded)
                    throw new FormatException();
                wrapped = recipient.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            }
            catch (Exception error) when (error is FormatException or CryptographicException or ArgumentException)
            {
                response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var original = response.Body;
            using var buffer = new MemoryStream();
            response.Body = buffer;
            try
            {
                await next(context);
                response.Body = original;
                if (HttpMethods.IsHead(request.Method) || response.StatusCode is 204 or 205 or 304 ||
                    buffer.Length == 0) return;

                var mediaType = response.ContentType?.Split(';', 2)[0].Trim();
                if (!(string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
                      mediaType?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) == true) ||
                    response.Headers.ContentDisposition.ToString()
                        .StartsWith("attachment", StringComparison.OrdinalIgnoreCase))
                {
                    buffer.Position = 0;
                    await buffer.CopyToAsync(original, context.RequestAborted);
                    return;
                }

                var data = Encrypt(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), key, wrapped);
                response.ContentLength = null;
                response.Headers.Remove("ETag");
                response.Headers.CacheControl = "no-store";
                await response.WriteAsJsonAsync(new { data }, context.RequestAborted);
            }
            finally
            {
                response.Body = original;
                CryptographicOperations.ZeroMemory(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
            }
        }
        catch (Exception) when (!response.HasStarted && !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError("API response delivery failed.");
            response.Clear();
            response.StatusCode = StatusCodes.Status500InternalServerError;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static string Encrypt(ReadOnlySpan<byte> plaintext, byte[] key, byte[] wrapped)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Aad);
        return string.Join(".", Protected, WebEncoders.Base64UrlEncode(wrapped),
            WebEncoders.Base64UrlEncode(nonce), WebEncoders.Base64UrlEncode(ciphertext),
            WebEncoders.Base64UrlEncode(tag));
    }
}
