namespace NoPlate.Api.Services;

/// <summary>An expected, user-facing error (bad input, not found, conflict). Mapped to an HTTP status by the exception middleware.</summary>
public class ApiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
    public static ApiException BadRequest(string m) => new(400, m);
    public static ApiException NotFound(string m) => new(404, m);
    public static ApiException Conflict(string m) => new(409, m);
    public static ApiException Forbidden(string m) => new(403, m);
}
