namespace TradeStation.Application.Security;

/// <summary>
/// Password rules in line with NIST SP 800-63B: length over complexity, a block-list of common
/// passwords, and no reuse of the account e-mail. No forced composition rules or rotation.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password1234", "password12345", "password123456", "123456789012", "1234567890123",
        "qwertyuiop12", "qwerty123456", "iloveyou1234", "letmein12345", "welcome12345",
        "administrator", "passw0rd1234", "abc123456789", "trustno11234", "monkey123456",
        "football1234", "baseball1234", "sunshine1234", "princess1234", "dragon123456",
        "tradestation", "tradestation1", "chenthur1234", "nifty50nifty50", "sensex123456",
    };

    public static IReadOnlyList<string> Validate(string? password, string? email)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password))
        {
            errors.Add("Password is required.");
            return errors;
        }

        if (password.Length < MinLength)
        {
            errors.Add($"Password must be at least {MinLength} characters.");
        }

        if (password.Length > MaxLength)
        {
            errors.Add($"Password must be at most {MaxLength} characters.");
        }

        if (Common.Contains(password))
        {
            errors.Add("This password is too common.");
        }

        if (password.Distinct().Count() <= 2)
        {
            errors.Add("Password must not be a repeated character pattern.");
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            var local = email.Split('@')[0];
            if (local.Length >= 4 && password.Contains(local, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Password must not contain your e-mail address.");
            }
        }

        return errors;
    }
}
