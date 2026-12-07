// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Count data: IG mappings <c>dv-count-to-count</c> (DV_COUNT and FHIR <c>Count</c>, whose unit is fixed to
/// UCUM <c>1</c>) and <c>integer-to-integer</c> (the Foundation <c>Integer</c>, a CLR <see cref="int"/>, and
/// FHIR <c>integer</c>, <c>unsignedInt</c> and <c>positiveInt</c>).
/// </summary>
/// <remarks>
/// Fidelity choice: the IG rows <c>fhir-count-system</c> and <c>fhir-count-code</c> are unmapped in both
/// directions, and a <c>Count.system</c>/<c>Count.code</c> holding the cnt-3 constants (UCUM, <c>1</c>) carries
/// no information DV_COUNT lacks. This converter nonetheless follows the reference implementation (RI 048cb61),
/// which reports each member whenever it is present, so reading a Count that states the constants is lossy.
/// Writing a Count emits the constants and reports nothing for them, because nothing is lost in that direction.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirCount = "Count";
    private const string FhirInteger = "integer";
    private const string FhirUnsignedInt = "unsignedInt";
    private const string FhirPositiveInt = "positiveInt";
    private const string RmDvCount = "DV_COUNT";
    private const string RmInteger = "Integer";
    private const string CountRow = "dv-count-to-count#";
    private const string IntegerValueRow = "integer-to-integer#integer.value";

    private static readonly string[] CountMembers = ["value", "comparator", "unit", "system", "code", "extension"];

    private static ConversionResult<FhirValue> CountToFhir(DvCount source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var json = CountJson(source, RmDvCount, rangeBound: false, issues);
        return FhirOutcome(FhirCount, options, issues, () => json!);
    }

    /// <summary>
    /// The FHIR Count JSON for <paramref name="source"/>; <see langword="null"/> when a fatal issue was added.
    /// A <paramref name="rangeBound"/> is a Range bound, which FHIR profiles as SimpleQuantity: it carries no
    /// comparator, so a bound status is dropped and reported at the SimpleQuantity status row.
    /// </summary>
    private static JsonObject? CountJson(DvCount source, string path, bool rangeBound, List<ConversionIssue> issues)
    {
        const string statusRow = CountRow + "dv-count.magnitude_status";
        string? comparator = null;
        if (!IsKnownStatus(source.MagnitudeStatus))
        {
            AddFatal(issues, $"{path}.magnitude_status", statusRow, $"magnitude_status '{source.MagnitudeStatus}' is not one of =, <, <=, >, >=, ~.");
        }
        else if (rangeBound)
        {
            if (source.MagnitudeStatus is not (null or "="))
            {
                AddWarning(issues, $"{path}.magnitude_status", SimpleQuantity.StatusRow, $"A Range bound is a SimpleQuantity, which has no comparator, so magnitude_status '{source.MagnitudeStatus}' was not carried.");
            }
        }
        else if (source.MagnitudeStatus == "~")
        {
            AddWarning(issues, $"{path}.magnitude_status[~]", statusRow, "An approximate count has no FHIR comparator and was not carried.");
        }
        else if (IsBoundStatus(source.MagnitudeStatus))
        {
            comparator = source.MagnitudeStatus;
        }

        if (source.Accuracy is not null || source.AccuracyIsPercent is not null)
        {
            AddWarning(issues, $"{path}.accuracy", ledgerRow: null, "Count has no accuracy, so accuracy and accuracy_is_percent were not carried.");
        }

        ReportOrderedDrops(source, path, CountRow + "dv-count.dv-amount-inherited", CountRow + "dv-count.dv-amount-inherited", CountRow + "dv-count.normal_status", issues);
        if (HasFatal(issues))
        {
            return null;
        }

        JsonObject json = new() { ["value"] = source.Magnitude };
        if (comparator is not null)
        {
            json["comparator"] = comparator;
        }

        json["system"] = Ucum;
        json["code"] = "1";
        return json;
    }

    private static ConversionResult<object> CountToOpenEhr(FhirValue source)
    {
        List<ConversionIssue> issues = [];
        var count = ReadCount(source.Value, source.FhirType, rangeBound: false, issues);
        return Outcome<object>(issues, () => count!);
    }

    /// <summary>
    /// The DV_COUNT a FHIR Count at <paramref name="path"/> describes; <see langword="null"/> when a fatal
    /// issue was added. A <paramref name="rangeBound"/> must also satisfy SimpleQuantity, so any comparator
    /// there is a profile violation.
    /// </summary>
    private static DvCount? ReadCount(JsonNode? node, string path, bool rangeBound, List<ConversionIssue> issues)
    {
        const string magnitudeRow = CountRow + "dv-count.magnitude";
        const string statusRow = CountRow + "dv-count.magnitude_status";
        if (node is not JsonObject json)
        {
            AddFatal(issues, path, magnitudeRow, "FHIR Count must be a JSON object.");
            return null;
        }

        DvCount count = new();
        if (!json.TryGetPropertyValue("value", out var value))
        {
            AddFatal(issues, $"{path}.value[absent]", magnitudeRow, "Count.value is required by DV_COUNT.magnitude.");
        }
        else if (!TryReadWhole(value, out var magnitude))
        {
            AddFatal(issues, $"{path}.value", magnitudeRow, "Count.value must be a whole JSON number within the 64-bit range of DV_COUNT.magnitude.");
        }
        else
        {
            count.Magnitude = magnitude;
        }

        if (json.TryGetPropertyValue("comparator", out var comparatorNode))
        {
            if (rangeBound)
            {
                AddFatal(issues, $"{path}.comparator", SimpleQuantity.StatusRow, "A Range bound is a SimpleQuantity, which does not allow a comparator.");
            }
            else if (!TryReadString(comparatorNode, out var comparator) || !(IsBoundStatus(comparator) || comparator == "ad"))
            {
                AddFatal(issues, $"{path}.comparator", statusRow, "Count.comparator must be one of <, <=, >=, >, ad.");
            }
            else if (comparator == "ad")
            {
                AddWarning(issues, $"{path}.comparator[ad]", statusRow, "Comparator 'ad' has no DV_COUNT form; the magnitude alone was carried.");
            }
            else
            {
                count.MagnitudeStatus = comparator;
            }
        }

        if (json.ContainsKey("unit"))
        {
            AddWarning(issues, $"{path}.unit", ledgerRow: null, "DV_COUNT has no unit, so Count.unit was not carried.");
        }

        // IG rows fhir:count.system and fhir:count.code are unmapped in both directions; the reference
        // implementation reports them whenever present, even as the cnt-3 constants, which carry nothing.
        if (json.TryGetPropertyValue("system", out var system))
        {
            AddWarning(
                issues,
                $"{path}.system",
                CountRow + "fhir:count.system",
                TryReadString(system, out var systemText) && systemText == Ucum
                    ? $"Count.system is the cnt-3 constant {Ucum}, which has no DV_COUNT counterpart."
                    : $"A Count system other than {Ucum} has no DV_COUNT counterpart and was not carried.");
        }

        if (json.TryGetPropertyValue("code", out var code))
        {
            AddWarning(
                issues,
                $"{path}.code",
                CountRow + "fhir:count.code",
                TryReadString(code, out var codeText) && codeText == "1"
                    ? "Count.code is the cnt-3 constant '1', which has no DV_COUNT counterpart."
                    : "A Count code other than UCUM '1' has no DV_COUNT counterpart and was not carried.");
        }

        foreach (var (url, _) in ReadExtensions(json, path, QuantityExtensions, issues))
        {
            AddWarning(issues, $"{path}.extension[{ExtensionName(url)}]", ledgerRow: null, $"DV_COUNT has no counterpart for the {ExtensionName(url)} extension, so it was not carried.");
        }

        ReportUnknownMembers(json, path, CountMembers, issues);
        return HasFatal(issues) ? null : count;
    }

    private static ConversionResult<FhirValue> IntegerToFhir(int source, string targetFhirType, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        if (IntegerRangeViolation(source, targetFhirType) is { } violation)
        {
            AddFatal(issues, $"{RmInteger}[{violation.SubCase}]", IntegerValueRow, violation.Message);
        }

        return FhirOutcome(targetFhirType, options, issues, () => JsonValue.Create(source));
    }

    private static ConversionResult<object> IntegerToOpenEhr(FhirValue source)
    {
        if (!TryReadWhole(source.Value, out var whole) || whole is < int.MinValue or > int.MaxValue)
        {
            return Malformed(source, IntegerValueRow, "a whole JSON number within the 32-bit integer range");
        }

        var issues = UncarriedPrimitiveElement(source, RmInteger);
        if (IntegerRangeViolation((int)whole, source.FhirType) is { } violation)
        {
            AddFatal(issues, source.FhirType, IntegerValueRow, violation.Message);
        }

        return Outcome<object>(issues, () => (int)whole);
    }

    /// <summary>
    /// The FHIR range a value breaks in a constrained FHIR integer type, if any. The IG cites one row,
    /// <c>integer.value</c>, for every sub-case; the sub-case names the path.
    /// </summary>
    private static (string SubCase, string Message)? IntegerRangeViolation(int value, string fhirType) => fhirType switch
    {
        FhirUnsignedInt when value < 0 => ("negative", $"{value} is negative; FHIR unsignedInt cannot hold it."),
        FhirPositiveInt when value <= 0 => ("non-positive", $"{value} is not positive; FHIR positiveInt cannot hold it."),
        _ => null,
    };
}