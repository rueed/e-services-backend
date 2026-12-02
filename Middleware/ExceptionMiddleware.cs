using TimeSheetSystem.Exceptions;

namespace TimeSheetSystem.Middleware;

public class ExceptionMiddleware
{
    private readonly RequestDelegate _next;// represent the next step int the http request pipline ,
                                           // readonly means that the order in the pipline must stay the same 
    private readonly ILogger<ExceptionMiddleware> _logger;// recored information , warnings , errors , trace code for debugging

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (BusinessException ex)
        {
            _logger.LogWarning(ex, "Business rule failed on {Path}", context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error on {Path}", context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            await context.Response.WriteAsJsonAsync(new { message = "Something went wrong." });
        }
       
    }
}