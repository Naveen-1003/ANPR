using Microsoft.AspNetCore.Mvc;
using NoPlate.Api.Services;

namespace NoPlate.Api.Middleware;

/// <summary>Turns any unhandled exception into a clean JSON error (RFC 7807) and logs the details server-side only.</summary>
public class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { /* client went away */ }
        catch (ApiException ex) when (!ctx.Response.HasStarted)
        {
            ctx.Response.Clear();
            ctx.Response.StatusCode = ex.Status;
            ctx.Response.ContentType = "application/problem+json";
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails { Status = ex.Status, Title = ex.Message });
        }
        catch (Exception ex)
        {
            var id = ctx.Items["CorrelationId"] as string ?? ctx.TraceIdentifier;
            log.LogError(ex, "Unhandled exception. CorrelationId={CorrelationId} {Method} {Path}", id, ctx.Request.Method, ctx.Request.Path);
            if (ctx.Response.HasStarted) throw;
            ctx.Response.Clear();
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            ctx.Response.ContentType = "application/problem+json";
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = 500, Title = "Something went wrong on the server.",
                Detail = $"Quote this id when reporting the problem: {id}"
            });
        }
    }
}
