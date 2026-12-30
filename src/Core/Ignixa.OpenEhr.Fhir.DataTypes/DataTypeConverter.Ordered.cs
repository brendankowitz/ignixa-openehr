// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Shared plumbing for the DV_ORDERED families (quantity, count, proportion, interval, temporal, duration):
/// issue accumulation, the inherited ordered/quantified fields no FHIR target carries, the HL7 quantity
/// extensions and lexical JSON number reads.
/// </summary>
/// <remarks>
/// A family accumulates every issue it finds rather than stopping at the first, so one call reports all
/// dropped and invalid fields; any <see cref="ConversionIssueSeverity.Fatal"/> issue makes the result
/// <see cref="Fidelity.Unmapped"/>.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string Ucum = "http://unitsofmeasure.org";
    private const string PrecisionUrl = "http://hl7.org/fhir/StructureDefinition/quantity-precision";
    private const string AccuracyUrl = "http://hl7.org/fhir/StructureDefinition/quantity-accuracy";

    /// <summary>The value when no fatal issue was found, otherwise an unmapped result carrying every issue.</summary>
    /// <param name="build">Produces the value; called only when <paramref name="issues"/> holds no fatal issue.</param>
    private static ConversionResult<T> Outcome<T>(List<ConversionIssue> issues, Func<T> build)
        where T : class =>
        HasFatal(issues) ? new(null, Fidelity.Unmapped, issues) : Converted(build(), issues);

    private static ConversionResult<FhirValue> FhirOutcome(string fhirType, ConversionOptions options, List<ConversionIssue> issues, Func<JsonNode> build) =>
        Outcome(issues, () => new FhirValue(fhirType, options.FhirVersion, build(), primitiveElement: null));

    private static bool HasFatal(List<ConversionIssue> issues) =>
        issues.Exists(issue => issue.Severity == ConversionIssueSeverity.Fatal);

    private static void AddWarning(List<ConversionIssue> issues, string path, string? ledgerRow, string message) =>
        issues.Add(new ConversionIssue(path, ConversionIssueSeverity.Warning, ledgerRow, message));

    private static void AddFatal(List<ConversionIssue> issues, string path, string? ledgerRow, string message) =>
        issues.Add(new ConversionIssue(path, ConversionIssueSeverity.Fatal, ledgerRow, message));

    /// <summary>
    /// Reports the DV_ORDERED fields no FHIR data type carries. An empty <c>other_reference_ranges</c> list
    /// holds nothing, so dropping it is not a loss.
    /// </summary>
    private static void ReportOrderedDrops(
        DvOrdered source, string path, string? normalRangeRow, string? otherReferenceRangesRow, string? normalStatusRow, List<ConversionIssue> issues)
    {
        if (source.NormalRange is not null)
        {
            AddWarning(issues, $"{path}.normal_range", normalRangeRow, "normal_range has no counterpart in the FHIR data type and was not carried.");
        }

        if (source.OtherReferenceRanges is { Count: > 0 })
        {
            AddWarning(issues, $"{path}.other_reference_ranges", otherReferenceRangesRow, "other_reference_ranges has no counterpart in the FHIR data type and was not carried.");
        }

        if (source.NormalStatus is not null)
        {
            AddWarning(issues, $"{path}.normal_status", normalStatusRow, "normal_status has no counterpart in the FHIR data type and was not carried.");
        }
    }

    /// <summary>Reports the DV_QUANTIFIED fields of a type whose FHIR target has no comparator or accuracy.</summary>
    private static void ReportQuantifiedDrops(DvQuantified source, string path, string? accuracyRow, List<ConversionIssue> issues)
    {
        if (source.MagnitudeStatus is not null)
        {
            AddWarning(issues, $"{path}.magnitude_status", ledgerRow: null, $"magnitude_status '{source.MagnitudeStatus}' has no counterpart in the FHIR data type and was not carried.");
        }

        if (source.Accuracy is not null || source is DvAmount { AccuracyIsPercent: not null })
        {
            AddWarning(issues, $"{path}.accuracy", accuracyRow, "accuracy has no counterpart in the FHIR data type and was not carried.");
        }
    }

    /// <summary>A real-valued RM <c>accuracy</c>; the generated RM types it as <see cref="object"/>.</summary>
    private static bool TryReal(object? value, out double real)
    {
        real = value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            decimal m => (double)m,
            _ => double.NaN,
        };

        return double.IsFinite(real);
    }

    /// <summary>Whether a DV_QUANTIFIED magnitude_status is a bound, which FHIR carries as a comparator.</summary>
    private static bool IsBoundStatus(string? status) => status is "<" or "<=" or ">" or ">=";

    /// <summary>The magnitude_status values the RM allows.</summary>
    private static bool IsKnownStatus(string? status) => status is null or "=" or "~" || IsBoundStatus(status);

    private static JsonObject PrecisionExtension(int precision) => new() { ["url"] = PrecisionUrl, ["valueInteger"] = precision };

    private static JsonObject AccuracyExtension(JsonNode value, string system, string code) =>
        new() { ["url"] = AccuracyUrl, ["valueQuantity"] = new JsonObject { ["value"] = value, ["system"] = system, ["code"] = code } };

    /// <summary>
    /// The lexical text of a JSON number, or <see langword="null"/> when the node is not one. A node built in
    /// code can hold a NaN or an infinity, which has no JSON text (serializing it throws); its .NET text
    /// (<c>NaN</c>, <c>Infinity</c>, <c>-Infinity</c>) is returned instead, and every number reader refuses it.
    /// </summary>
    private static string? NumberText(JsonNode? node)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
        {
            return null;
        }

        // A parsed number keeps its text, even 1e400, which would read as an infinite double.
        if (value.TryGetValue<JsonElement>(out var element))
        {
            return element.GetRawText();
        }

        return value.TryGetValue<double>(out var real) && !double.IsFinite(real) ? real.ToString(CultureInfo.InvariantCulture)
            : value.TryGetValue<float>(out var single) && !float.IsFinite(single) ? single.ToString(CultureInfo.InvariantCulture)
            : value.TryGetValue<Half>(out var half) && !Half.IsFinite(half) ? half.ToString(CultureInfo.InvariantCulture)
            : value.ToJsonString();
    }

    /// <summary>
    /// The double nearest the JSON number <paramref name="text"/>, reporting at <paramref name="path"/> any change
    /// to its value (see <see cref="ReportRounding"/>); <see langword="null"/> when a fatal issue was added
    /// because the number is beyond the range of a double or rounds to zero.
    /// </summary>
    private static double? ReadDouble(string text, string path, string? ledgerRow, List<ConversionIssue> issues)
    {
        // A JSON number always parses; one beyond the double range parses as an infinity, and a code-built
        // non-finite number arrives as its .NET text (see NumberText).
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            AddFatal(issues, path, ledgerRow, $"{text} is not a finite number within the range of a double.");
            return null;
        }

        return ReportRounding(text, value.ToString("R", CultureInfo.InvariantCulture), path, ledgerRow, issues) ? value : null;
    }

    /// <summary>
    /// The decimal nearest the JSON number <paramref name="text"/>, reporting at <paramref name="path"/> any change
    /// to its value (see <see cref="ReportRounding"/>); <see langword="null"/> when a fatal issue was added
    /// because the number is beyond the range of a decimal or rounds to zero.
    /// </summary>
    private static decimal? ReadDecimal(string text, string path, string? ledgerRow, List<ConversionIssue> issues)
    {
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            AddFatal(issues, path, ledgerRow, $"{text} is not a finite number within the range of a decimal.");
            return null;
        }

        return ReportRounding(text, value.ToString(CultureInfo.InvariantCulture), path, ledgerRow, issues) ? value : null;
    }

    /// <summary>
    /// Compares the exact decimal value of <paramref name="exact"/> with <paramref name="held"/>, the decimal
    /// the RM value round-trips to (the shortest round-trip form of a double, the full form of a decimal).
    /// Trailing zeros, scale and exponent form are not changes, so <c>0.1</c> read into a double is unchanged.
    /// A nonzero rounding is a warning under <c>{path}[rounded]</c>; a nonzero number that becomes zero or
    /// changes sign is fatal there, and the method returns <see langword="false"/>.
    /// </summary>
    private static bool ReportRounding(string exact, string held, string path, string? ledgerRow, List<ConversionIssue> issues)
    {
        var source = Canonical(exact);
        var target = Canonical(held);
        if (source == target)
        {
            return true;
        }

        if (source.Digits.Length > 0 && (target.Digits.Length == 0 || target.Negative != source.Negative))
        {
            AddFatal(issues, $"{path}[rounded]", ledgerRow, $"{exact} would become {held}, which loses its magnitude or sign.");
            return false;
        }

        AddWarning(issues, $"{path}[rounded]", ledgerRow, $"{exact} was rounded to {held}, the nearest value the openEHR type holds.");
        return true;
    }

    /// <summary>
    /// A decimal numeral as (sign, significant digits without leading or trailing zeros, exponent), so that
    /// <c>1.50</c>, <c>15E-1</c> and <c>0.0150e2</c> compare equal; every zero, signed or not, is
    /// <c>(false, "", 0)</c>. The text is a JSON number or a .NET round-trip form, both well formed.
    /// </summary>
    private static (bool Negative, string Digits, long Exponent) Canonical(string numeral)
    {
        var negative = numeral.StartsWith('-', StringComparison.Ordinal);
        var unsigned = numeral.AsSpan(negative ? 1 : 0);
        long exponent = 0;
        var exponentAt = unsigned.IndexOfAny('e', 'E');
        if (exponentAt >= 0)
        {
            // A JSON exponent may have any number of digits; one beyond a long saturates, which keeps the
            // comparison meaningful because no double or decimal is that large or small.
            var exponentText = unsigned[(exponentAt + 1)..];
            if (!long.TryParse(exponentText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
            {
                exponent = exponentText[0] == '-' ? long.MinValue / 2 : long.MaxValue / 2;
            }

            unsigned = unsigned[..exponentAt];
        }

        var point = unsigned.IndexOf('.');
        var digits = point >= 0 ? string.Concat(unsigned[..point], unsigned[(point + 1)..]) : unsigned.ToString();
        if (point >= 0)
        {
            exponent -= unsigned.Length - point - 1;
        }

        var significant = digits.TrimStart('0');
        if (significant.Length == 0)
        {
            return (false, string.Empty, 0);
        }

        var trimmed = significant.TrimEnd('0');
        return (negative, trimmed, exponent + (significant.Length - trimmed.Length));
    }

    /// <summary>
    /// A JSON number with no fractional part that fits a <see cref="long"/>; <c>3.0</c> and <c>1e2</c> qualify.
    /// Wholeness is judged on the number's text, because <see cref="decimal"/> parsing rounds away a fraction
    /// beyond its 28 decimal places (<c>1e-30</c> would otherwise read as a whole 0).
    /// </summary>
    private static bool TryReadWhole(JsonNode? node, out long value)
    {
        value = 0;
        if (NumberText(node) is not { } text
            || !IsWholeNumberText(text)
            || !decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            || number < long.MinValue
            || number > long.MaxValue)
        {
            return false;
        }

        value = (long)number;
        return true;
    }

    /// <summary>
    /// Whether the text of a JSON number denotes a whole number: every digit that the exponent leaves after
    /// the decimal point is zero.
    /// </summary>
    private static bool IsWholeNumberText(string text)
    {
        var exponentAt = text.IndexOfAny(['e', 'E']);
        var exponent = 0;
        if (exponentAt >= 0 && !int.TryParse(text.AsSpan(exponentAt + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
        {
            return false;
        }

        var mantissa = (exponentAt >= 0 ? text[..exponentAt] : text).TrimStart('-');
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var integerDigits = point >= 0 ? point : mantissa.Length;
        var digits = point >= 0 ? string.Concat(mantissa.AsSpan(0, point), mantissa.AsSpan(point + 1)) : mantissa;
        var fractionStart = (int)Math.Clamp((long)integerDigits + exponent, 0, digits.Length);
        return digits.AsSpan(fractionStart).TrimStart('0').IsEmpty;
    }

    private static bool TryReadString(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is not JsonValue json || json.GetValueKind() != JsonValueKind.String || !json.TryGetValue<string>(out var text))
        {
            return false;
        }

        value = text;
        return true;
    }

    /// <summary>One warning, without a ledger row, per member of <paramref name="source"/> outside <paramref name="known"/>.</summary>
    private static void ReportUnknownMembers(JsonObject source, string path, IReadOnlyCollection<string> known, List<ConversionIssue> issues)
    {
        foreach (var (name, _) in source)
        {
            if (!known.Contains(name))
            {
                AddWarning(issues, $"{path}.{name}", ledgerRow: null, $"FHIR {path}.{name} has no openEHR counterpart and was not carried.");
            }
        }
    }

    /// <summary>
    /// The extensions of <paramref name="source"/> as (url, extension) pairs. A malformed entry, or one
    /// whose URL is not in <paramref name="known"/>, is reported as dropped and left out.
    /// </summary>
    private static List<(string Url, JsonObject Extension)> ReadExtensions(JsonObject source, string path, IReadOnlyCollection<string> known, List<ConversionIssue> issues)
    {
        List<(string, JsonObject)> extensions = [];
        if (!source.TryGetPropertyValue("extension", out var node))
        {
            return extensions;
        }

        if (node is not JsonArray array)
        {
            AddWarning(issues, $"{path}.extension", ledgerRow: null, $"FHIR {path}.extension is not an array and was not carried.");
            return extensions;
        }

        foreach (var entry in array)
        {
            if (entry is not JsonObject extension || !TryReadString(extension["url"], out var url))
            {
                AddWarning(issues, $"{path}.extension", ledgerRow: null, $"An entry of FHIR {path}.extension has no url and was not carried.");
            }
            else if (!known.Contains(url))
            {
                AddWarning(issues, $"{path}.extension[{url}]", ledgerRow: null, $"The extension {url} has no openEHR counterpart and was not carried.");
            }
            else
            {
                extensions.Add((url, extension));
            }
        }

        return extensions;
    }

    /// <summary>The last segment of an HL7 extension URL, as the IG ledger names it: <c>quantity-precision</c>.</summary>
    private static string ExtensionName(string url) => url[(url.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
}
