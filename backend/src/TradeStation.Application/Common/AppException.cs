namespace TradeStation.Application.Common;

/// <summary>
/// An expected failure with an HTTP status and a stable error code. Thrown by use cases and
/// translated into the error envelope by the API.
/// </summary>
public sealed class AppException : Exception
{
    public AppException(int statusCode, string code, string message, IReadOnlyDictionary<string, string[]>? details = null)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        Details = details;
    }

    public int StatusCode { get; }

    public string Code { get; }

    public IReadOnlyDictionary<string, string[]>? Details { get; }

    public TimeSpan? RetryAfter { get; init; }

    public static AppException Validation(string code, string message, IReadOnlyDictionary<string, string[]>? details = null) =>
        new(400, code, message, details);

    public static AppException Unauthorized(string code, string message) => new(401, code, message);

    public static AppException Forbidden(string code, string message) => new(403, code, message);

    public static AppException NotFound(string code, string message) => new(404, code, message);

    public static AppException Conflict(string code, string message) => new(409, code, message);

    public static AppException Locked(string code, string message, TimeSpan retryAfter) =>
        new(423, code, message) { RetryAfter = retryAfter };
}
