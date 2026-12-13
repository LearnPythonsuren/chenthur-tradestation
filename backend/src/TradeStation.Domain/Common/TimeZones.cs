namespace TradeStation.Domain.Common;

/// <summary>
/// Time-zone rules. All instants are stored in UTC; a time zone is only a display preference.
/// Indian market sessions default to Asia/Kolkata (spec §0 rule 12).
/// </summary>
public static class TimeZones
{
    public const string IndiaStandardTime = "Asia/Kolkata";

    /// <summary>Returns true when <paramref name="ianaId"/> is a known IANA time-zone identifier.</summary>
    public static bool IsValidIana(string? ianaId)
    {
        if (string.IsNullOrWhiteSpace(ianaId) || ianaId.Length > 64)
        {
            return false;
        }

        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(ianaId);
            // On Windows FindSystemTimeZoneById also accepts Windows IDs; require IANA form.
            return tz.HasIanaId || TimeZoneInfo.TryConvertIanaIdToWindowsId(ianaId, out _);
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    public static string Require(string? ianaId)
    {
        if (!IsValidIana(ianaId))
        {
            throw new DomainException("VALIDATION_TIMEZONE", $"'{ianaId}' is not a valid IANA time zone.");
        }

        return ianaId!;
    }

    /// <summary>Converts a UTC instant to wall-clock time in the given zone, for display only.</summary>
    public static DateTimeOffset ToZone(DateTimeOffset utc, string ianaId)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(Require(ianaId));
        return TimeZoneInfo.ConvertTime(utc, tz);
    }
}
