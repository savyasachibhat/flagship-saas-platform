using System.Text.RegularExpressions;

namespace SupportHub.Api.Domain.ValueObjects;

/// <summary>
/// DDD tactical pattern: a value object that makes "an invalid email address" unrepresentable
/// once constructed - every other layer (notifications, the GraphQL schema, the REST DTOs) can
/// trust a CustomerEmail's Value is well-formed without re-validating it, because the only way
/// to get one is through this constructor.
/// </summary>
public sealed partial record EmailAddress
{
    public string Value { get; }

    public EmailAddress(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !EmailPattern().IsMatch(value))
        {
            throw new ArgumentException($"'{value}' is not a valid email address.", nameof(value));
        }

        Value = value;
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();
}
