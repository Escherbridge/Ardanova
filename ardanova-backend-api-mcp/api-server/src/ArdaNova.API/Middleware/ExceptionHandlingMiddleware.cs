namespace ArdaNova.API.Middleware;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

/// <summary>Last-resort handler: unexpected exceptions become an opaque 500 envelope. See AGENTS.md §Error envelope.</summary>
public class ExceptionHandlingMiddleware
{
    public const string ServerErrorMessage = "An error occurred processing your request.";
    public const string BadRequestMessage = "The request could not be read.";
    public const string InvalidValueMessage = "The request contained an invalid value.";
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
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
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The caller disconnected; there is nobody left to answer.
        }
        catch (Exception ex)
        {
            var (statusCode, message) = Classify(ex);
            if (statusCode >= StatusCodes.Status500InternalServerError)
                _logger.LogError("Unhandled {ExceptionType} (root {RootExceptionType}) for {Method} {Route} correlation {CorrelationId}{StackTrace}", ex.GetType().Name, RootType(ex), RequestLoggingMiddleware.NormalizeMethod(context.Request.Method), RequestLoggingMiddleware.RouteTemplate(context), CorrelationIdMiddleware.Current(context), Environment.NewLine + ex.StackTrace);
            else
                _logger.LogWarning("Rejected request ({ExceptionType}) for {Method} {Route} with {StatusCode} correlation {CorrelationId}", ex.GetType().Name, RequestLoggingMiddleware.NormalizeMethod(context.Request.Method), RequestLoggingMiddleware.RouteTemplate(context), statusCode, CorrelationIdMiddleware.Current(context));

            if (context.Response.HasStarted)
            {
                _logger.LogWarning("Response already started for {Method} {Route} correlation {CorrelationId}; aborting instead of writing an error envelope", RequestLoggingMiddleware.NormalizeMethod(context.Request.Method), RequestLoggingMiddleware.RouteTemplate(context), CorrelationIdMiddleware.Current(context));
                throw;
            }

            context.Response.Clear();
            await ApiErrorEnvelope.WriteAsync(context, statusCode, message);
        }
    }

    /// <summary>Exception messages can carry request data (Enum.Parse values, database row detail), so logs get types and the stack only.</summary>
    private static string RootType(Exception exception)
    {
        while (exception.InnerException is not null)
            exception = exception.InnerException;
        return exception.GetType().Name;
    }

    /// <summary>Maps an escaped exception to a status and a fixed message; exception text is never echoed.</summary>
    internal static (int StatusCode, string Message) Classify(Exception exception) => exception switch
    {
        BadHttpRequestException badRequest when badRequest.StatusCode is >= 400 and < 500
            => (badRequest.StatusCode, BadRequestMessage),
        ArgumentNullException
            => (StatusCodes.Status500InternalServerError, ServerErrorMessage),
        ArgumentException
            => (StatusCodes.Status400BadRequest, InvalidValueMessage),
        _ => ClassifyDatabaseFault(exception)
            ?? (StatusCodes.Status500InternalServerError, ServerErrorMessage)
    };

    /// <summary>Maps a PostgreSQL data or constraint fault caused by the request to 4xx; see AGENTS.md §Database faults.</summary>
    private static (int StatusCode, string Message)? ClassifyDatabaseFault(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.GetType().GetProperty("SqlState")?.GetValue(current) is not string sqlState)
                continue;

            return sqlState switch
            {
                UniqueViolation => (StatusCodes.Status409Conflict, ConflictMessage),
                ForeignKeyViolation or CheckViolation
                    => (StatusCodes.Status400BadRequest, InvalidValueMessage),
                _ when sqlState.StartsWith(DataExceptionClass, StringComparison.Ordinal)
                    => (StatusCodes.Status400BadRequest, InvalidValueMessage),
                _ => null,
            };
        }
        return null;
    }

    public const string ConflictMessage = "The request conflicts with existing data.";
    private const string DataExceptionClass = "22";
    private const string UniqueViolation = "23505";
    private const string ForeignKeyViolation = "23503";
    private const string CheckViolation = "23514";
}

public static class ExceptionHandlingMiddlewareExtensions
{
    public static IApplicationBuilder UseExceptionHandling(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<ExceptionHandlingMiddleware>();
    }
}
