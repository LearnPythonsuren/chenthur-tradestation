namespace TradeStation.Contracts.Common;

/// <summary>Every non-2xx API response uses this shape.</summary>
public sealed record ErrorEnvelope(ErrorBody Error);

/// <param name="Code">Stable machine-readable code, e.g. AUTH_INVALID_CREDENTIALS.</param>
/// <param name="Message">Human-readable message. Safe to display; never contains secrets.</param>
/// <param name="CorrelationId">Matches the X-Correlation-Id response header and server logs.</param>
/// <param name="Details">Field-level validation errors, if any.</param>
public sealed record ErrorBody(
    string Code,
    string Message,
    string CorrelationId,
    IReadOnlyDictionary<string, string[]>? Details = null);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
