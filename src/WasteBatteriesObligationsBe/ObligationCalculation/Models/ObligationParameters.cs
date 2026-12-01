using MongoDB.Bson.Serialization.Attributes;
using System.Text.Json.Serialization;
using WasteBatteriesObligationsBe.Utils.Mongo;
using WasteBatteriesObligationsBe.Utils.Text;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Models;

// The policy values used for this version, and how many years of the window had a submission.
// A later change cannot alter it.
[BsonIgnoreExtraElements]
[BsonNoId]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ObligationParameters
{
    // Divide by the years in the window whose quartersOfData is above 0.
    public const string YearsWithData = "yearsWithData";

    public ObligationTarget Target { get; init; } = new();

    // The window length copied from config. The placed-on-market list has one entry per year of this window.
    public int WindowYearsInConfig { get; init; }

    // Years in that window with a submission. This is the denominator. It is lower when a year is missing.
    public int WindowYearsForCalc { get; init; }

    public string DenominatorRule { get; init; } = string.Empty;

    public ObligationParameters Trimmed() => this with
    {
        DenominatorRule = StringValues.TrimToEmpty(DenominatorRule),
        Target = Target?.Trimmed()!
    };
}

// target.value is a percentage when type is percentage, so "45.00" means 45%.
[BsonIgnoreExtraElements]
[BsonNoId]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ObligationTarget
{
    public const string Percentage = "percentage";

    public string Type { get; init; } = string.Empty;

    // String decimal at the API, Decimal128 at rest.
    [BsonSerializer(typeof(StringDecimal128Serializer))]
    public string Value { get; init; } = string.Empty;

    public ObligationTarget Trimmed() => this with
    {
        Type = StringValues.TrimToEmpty(Type),
        Value = StringDecimal128Serializer.CanonicalOrOriginal(Value)
    };
}
