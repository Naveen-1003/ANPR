using System.Diagnostics;

namespace NoPlate.Api.Middleware;

/// <summary>
/// One structured log line per request: method, path, status, duration, user, IP, correlation id.
/// Never logs request/response bodies, query strings, tokens, passwords or images.
/// Adds an X-Correlation-Id response header so a problem reported by a user can be found in the logs.
/// </summary>
public class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        var id = ctx.Request.Headers["X-Correlation-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64) id = Guid.NewGuid().ToString("N")[..12];
        ctx.Items["CorrelationId"] = id;
        ctx.Response.OnStarting(() => { ctx.Response.Headers["X-Correlation-Id"] = id; return Task.CompletedTask; });

        var sw = Stopwatch.StartNew();
        try { await next(ctx); }
        finally
        {
            sw.Stop();
            var path = ctx.Request.Path.Value ?? "";
            if (!path.StartsWith("/hubs") && !path.StartsWith("/scalar") && !path.StartsWith("/openapi"))
            {
                var status = ctx.Response.StatusCode;
                var level = status >= 500 ? LogLevel.Error : status >= 400 ? LogLevel.Warning : LogLevel.Information;
                log.Log(level, "HTTP {Method} {Path} -> {Status} in {Elapsed} ms | user={User} ip={Ip} cid={CorrelationId}",
                    ctx.Request.Method, path, status, sw.ElapsedMilliseconds,
                    ctx.User.Identity?.IsAuthenticated == true ? ctx.User.Identity.Name : "anonymous",
                    ctx.Connection.RemoteIpAddress, id);
            }
        }
    }
}
