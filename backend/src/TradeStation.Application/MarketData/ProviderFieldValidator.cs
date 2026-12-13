using System.Text.RegularExpressions;
using TradeStation.Application.Common;

namespace TradeStation.Application.MarketData;

public sealed record ValidatedFields(Dictionary<string, string> Settings, Dictionary<string, string> Secrets);

/// <summary>
/// Checks submitted values against the adapter's declared fields. Unknown keys are rejected, so a secret
/// can never be stored as a plain-text setting by mistake. Error messages never echo submitted values.
/// </summary>
public static partial class ProviderFieldValidator
{
    public static ValidatedFields Validate(
        ProviderDescriptor descriptor,
        IReadOnlyDictionary<string, string>? settings,
        IReadOnlyDictionary<string, string>? secrets)
    {
        settings ??= new Dictionary<string, string>();
        secrets ??= new Dictionary<string, string>();
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var outSettings = new Dictionary<string, string>(StringComparer.Ordinal);
        var outSecrets = new Dictionary<string, string>(StringComparer.Ordinal);

        Check(settings, ProviderFieldKind.Text, "settings", outSettings);
        Check(secrets, ProviderFieldKind.Secret, "secrets", outSecrets);

        if (errors.Count > 0)
        {
            throw AppException.Validation("VALIDATION_FAILED", "Some connection fields are missing or invalid.", errors);
        }

        return new ValidatedFields(outSettings, outSecrets);

        void Check(IReadOnlyDictionary<string, string> submitted, ProviderFieldKind kind, string group, Dictionary<string, string> output)
        {
            var fields = descriptor.Fields.Where(f => f.Kind == kind).ToDictionary(f => f.Key, StringComparer.Ordinal);
            var noun = kind == ProviderFieldKind.Secret ? "secret" : "setting";
            foreach (var key in submitted.Keys.Where(k => !fields.ContainsKey(k)))
            {
                var declared = descriptor.Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
                if (declared is not null)
                {
                    // A declared field in the wrong group (for example a secret sent as a plain setting): safe to name.
                    errors[$"{group}.{declared.Key}"] = [$"{declared.Label} must be sent as a {(declared.Kind == ProviderFieldKind.Secret ? "secret" : "setting")}."];
                }
                else
                {
                    // Unknown names are never repeated back: a pasted secret can end up as a key.
                    var accepted = fields.Count == 0 ? "none" : string.Join(", ", fields.Keys.Order(StringComparer.Ordinal));
                    errors[group] = [$"An unknown {noun} name was sent. This provider accepts: {accepted}."];
                }
            }

            foreach (var field in fields.Values)
            {
                var value = submitted.TryGetValue(field.Key, out var raw) ? raw?.Trim() : null;
                var path = $"{group}.{field.Key}";
                if (string.IsNullOrEmpty(value))
                {
                    if (field.Required)
                    {
                        errors[path] = [$"{field.Label} is required."];
                    }

                    continue;
                }

                if (value.Length > field.MaxLength)
                {
                    errors[path] = [$"{field.Label} must be at most {field.MaxLength} characters."];
                }
                else if (field.MinLength is { } min && value.Length < min)
                {
                    errors[path] = [$"{field.Label} must be at least {min} characters."];
                }
                else if (ControlCharacters().IsMatch(value))
                {
                    errors[path] = [$"{field.Label} contains characters that are not allowed."];
                }
                else
                {
                    output[field.Key] = value;
                }
            }
        }
    }

    [GeneratedRegex(@"[\p{Cc}]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex ControlCharacters();
}
