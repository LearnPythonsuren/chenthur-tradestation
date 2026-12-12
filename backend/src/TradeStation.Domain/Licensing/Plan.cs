using TradeStation.Domain.Common;

namespace TradeStation.Domain.Licensing;

/// <summary>
/// A configurable software plan. Prices, taxes and billing period are data, editable by the
/// platform owner; nothing about plans is hard-coded (spec §3.2).
/// </summary>
public sealed class Plan
{
    private Plan()
    {
        Code = string.Empty;
        Name = string.Empty;
        Currency = "INR";
        Features = new Dictionary<string, bool>();
        Limits = new Dictionary<string, long>();
    }

    public Plan(
        Guid id,
        string code,
        string name,
        BillingPeriod billingPeriod,
        decimal price,
        string currency,
        decimal taxRatePercent,
        bool priceIncludesTax,
        IDictionary<string, bool> features,
        IDictionary<string, long> limits,
        DateTimeOffset now)
    {
        Id = id;
        Code = NormalizeCode(code);
        CreatedAt = now;
        Active = true;
        Features = new Dictionary<string, bool>();
        Limits = new Dictionary<string, long>();
        Name = string.Empty;
        Currency = string.Empty;
        Update(name, billingPeriod, price, currency, taxRatePercent, priceIncludesTax, features, limits, true, now);
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public BillingPeriod BillingPeriod { get; private set; }

    /// <summary>List price per billing period. Decimal, never floating point.</summary>
    public decimal Price { get; private set; }

    /// <summary>ISO 4217 code.</summary>
    public string Currency { get; private set; }

    public decimal TaxRatePercent { get; private set; }

    public bool PriceIncludesTax { get; private set; }

    public Dictionary<string, bool> Features { get; private set; }

    public Dictionary<string, long> Limits { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static string NormalizeCode(string code)
    {
        var c = Guard.NotBlank(code, "Plan code", 50).ToUpperInvariant();
        if (!c.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
        {
            throw new DomainException("VALIDATION_PLAN_CODE", "Plan code may contain only letters, digits and underscores.");
        }

        return c;
    }

    public void Update(
        string name,
        BillingPeriod billingPeriod,
        decimal price,
        string currency,
        decimal taxRatePercent,
        bool priceIncludesTax,
        IDictionary<string, bool> features,
        IDictionary<string, long> limits,
        bool active,
        DateTimeOffset now)
    {
        if (price < 0)
        {
            throw new DomainException("VALIDATION_PRICE", "Price cannot be negative.");
        }

        if (taxRatePercent is < 0 or > 100)
        {
            throw new DomainException("VALIDATION_TAX", "Tax rate must be between 0 and 100 percent.");
        }

        var unknownFeature = features.Keys.FirstOrDefault(k => !FeatureKeys.All.Contains(k));
        if (unknownFeature is not null)
        {
            throw new DomainException("VALIDATION_FEATURE", $"Unknown feature '{unknownFeature}'.");
        }

        var unknownLimit = limits.Keys.FirstOrDefault(k => !LimitKeys.All.Contains(k));
        if (unknownLimit is not null)
        {
            throw new DomainException("VALIDATION_LIMIT", $"Unknown limit '{unknownLimit}'.");
        }

        if (limits.Values.Any(v => v < 0))
        {
            throw new DomainException("VALIDATION_LIMIT", "Limits cannot be negative.");
        }

        var cur = Guard.NotBlank(currency, "Currency", 3).ToUpperInvariant();
        if (cur.Length != 3 || !cur.All(char.IsAsciiLetterUpper))
        {
            throw new DomainException("VALIDATION_CURRENCY", "Currency must be a 3-letter ISO 4217 code.");
        }

        Name = Guard.NotBlank(name, "Plan name", 100);
        BillingPeriod = billingPeriod;
        Price = decimal.Round(price, 2, MidpointRounding.ToEven);
        Currency = cur;
        TaxRatePercent = decimal.Round(taxRatePercent, 2, MidpointRounding.ToEven);
        PriceIncludesTax = priceIncludesTax;
        Features = new Dictionary<string, bool>(features);
        Limits = new Dictionary<string, long>(limits);
        Active = active;
        UpdatedAt = now;
    }

    public bool HasFeature(string key) => Features.TryGetValue(key, out var on) && on;

    public long? GetLimit(string key) => Limits.TryGetValue(key, out var v) ? v : null;
}
