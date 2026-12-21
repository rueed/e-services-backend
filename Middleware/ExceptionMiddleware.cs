using Microsoft.Data.SqlClient;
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
        catch (Exception ex) when (context.RequestAborted.IsCancellationRequested &&
            (ex.GetBaseException() is OperationCanceledException ||
             ex.GetBaseException() is SqlException sql && sql.Errors.Cast<SqlError>()
                 .Any(error => error.Number == 0 && error.State == 0 && error.Class == 11)))
        {
            _logger.LogInformation("Request aborted on {Path}", context.Request.Path);
            if (!context.Response.HasStarted) context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        }
        catch (SqlException ex) when (ex.Number == 51003 && !context.Response.HasStarted)
        {
            _logger.LogWarning("Browser group lock unavailable on {Path}", context.Request.Path);
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new { message = "Browser session busy. Please retry." });
        }
        catch (BusinessException ex)
        {
            _logger.LogWarning("Business rule failed.");

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { message = ex.Message });
        }
        catch (Exception)
        {
            _logger.LogError("Unexpected request error.");

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            await context.Response.WriteAsJsonAsync(new { message = "Something went wrong." });
        }
       
    }
}