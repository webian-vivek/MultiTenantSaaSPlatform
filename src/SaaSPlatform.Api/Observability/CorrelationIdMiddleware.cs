using Serilog.Context;

namespace SaaSPlatform.Api.Observability;

/// <summary>
/// Gives every request a correlation id, so one request can be followed through all its log lines (and across services).
/// If the caller sends a usable <c>X-Correlation-Id</c>, that id is kept, otherwise a new one is made.
/// The id goes back in the response header and onto every log line of the request.
/// </summary>
public class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "correlation-id";

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var incoming = context.Request.Headers[HeaderName].ToString();
        var id = IsUsable(incoming) ? incoming : Guid.NewGuid().ToString("N");

        context.Items[ItemKey] = id;
        context.Response.Headers[HeaderName] = id;

        using (LogContext.PushProperty("CorrelationId", id))
        {
            await next(context);
        }
    }

    /// <summary>
    /// The id is copied into logs and headers, so only a short value of letters, digits, dash and underscore is accepted.
    /// That stops a caller from putting line breaks or a huge text into the log (log forging).
    /// </summary>
    public static bool IsUsable(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= 64
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
