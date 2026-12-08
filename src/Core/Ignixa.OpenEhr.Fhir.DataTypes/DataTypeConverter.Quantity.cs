// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Quantity data: IG mappings <c>dv-quantity-to-quantity</c>, <c>dv-quantity-to-simple-quantity</c> and
/// <c>dv-quantity-to-money</c>.
/// </summary>
/// <remarks>
/// <para>
/// A missing <c>units_system</c> is sent as UCUM, because FHIR invariant <c>qty-3</c> requires a system
/// beside a code and openEHR reads an absent system as UCUM; the supplied default is reported because it
/// comes back as an explicit <c>units_system</c>. <c>accuracy</c> travels in the HL7
/// <c>quantity-accuracy</c> extension, whose only discriminator is its unit: <c>%</c> for a percentage,
/// otherwise the quantity's own unit.
/// </para>
/// <para>
/// Money has no system element. IG f2e891a row <c>dv-quantity.money.units_system</c> is lossless/lossless:
/// <c>currency</c>'s required binding entails ISO 4217, and reading Money supplies the same constant back,
/// so an explicit ISO 4217 <c>units_system</c> is carried without an issue (the RI at 048cb61 still reports
/// it). Only that explicit system is accepted; a different or absent system is refused under
/// <c>units_system[not-iso-4217]</c>, because an absent openEHR <c>units_system</c> means UCUM.
/// <c>units_display_name</c> travels in the <c>rendered-value</c> extension on <c>_currency</c>, which
/// <c>rendered-value</c>'s <c>code</c> context allows.
/// </para>
/// <para>
/// DV_ORDINAL and DV_SCALE have no data-type converter. The IG maps them only inside an archetype-aware
/// observation component (<c>dv-ordinal-to-observation-component</c> and
/// <c>dv-scale-to-observation-component</c>: rows <c>value</c>, <c>symbol</c>, <c>normal_status</c> and
/// <c>dv-ordered-inherited</c>), where the ordinal's code and value land in separate elements chosen by the
/// archetype; on their own they fall through to the dispatch's unmapped result.
/// </para>
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirQuantity = "Quantity";
    private const string FhirSimpleQuantity = "SimpleQuantity";
    private const string FhirMoney = "Money";
    private const string RmDvQuantity = "DV_QUANTITY";
    private const string Iso4217 = "urn:iso:std:iso:4217";
    private const string RenderedValueUrl = "http://hl7.org/fhir/StructureDefinition/rendered-value";
    private const string MoneyRow = "dv-quantity-to-money#dv-quantity.money.";
    private const string QuantityRow = "dv-quantity-to-quantity#dv-quantity.";
    private const string SimpleQuantityRow = "dv-quantity-to-simple-quantity#dv-quantity.simple.";

    private static readonly QuantityProfile FullQuantity = new(FhirQuantity, QuantityRow + "magnitude", QuantityRow + "magnitude_status", CarriesComparator: true);
    private static readonly QuantityProfile SimpleQuantity = new(FhirSimpleQuantity, SimpleQuantityRow + "value", SimpleQuantityRow + "magnitude_status", CarriesComparator: false);
    private static readonly string[] QuantityMembers = ["value", "comparator", "unit", "system", "code", "extension"];
    private static readonly string[] QuantityExtensions = [PrecisionUrl, AccuracyUrl];
    private static readonly string[] MoneyMembers = ["value", "_value", "currency", "_currency"];

    private static ConversionResult<FhirValue> QuantityToFhir(DvQuantity source, QuantityProfile profile, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        var json = QuantityJson(source, RmDvQuantity, profile, options.QuantityUnit, issues);
        return FhirOutcome(profile.FhirType, options, issues, () => json!);
    }

    private static ConversionResult<object> QuantityToOpenEhr(FhirValue source, QuantityProfile profile)
    {
        List<ConversionIssue> issues = [];
        var quantity = ReadQuantity(source.Value, source.FhirType, profile, issues);
        return Outcome<object>(issues, () => quantity!);
    }

    /// <summary>
    /// The FHIR (Simple)Quantity JSON for <paramref name="source"/>, reporting at <paramref name="path"/>;
    /// <see langword="null"/> when a fatal issue was added. <paramref name="unitPolicy"/> decides whether a
    /// missing display name leaves <c>unit</c> absent or takes the coded units.
    /// </summary>
    private static JsonObject? QuantityJson(DvQuantity source, string path, QuantityProfile profile, QuantityUnitPolicy unitPolicy, List<ConversionIssue> issues)
    {
        if (!double.IsFinite(source.Magnitude))
        {
            AddFatal(issues, $"{path}.magnitude", profile.MagnitudeRow, $"magnitude {source.Magnitude} is not a finite number.");
        }

        var hasUnits = !string.IsNullOrWhiteSpace(source.Units);
        if (!hasUnits)
        {
            AddFatal(issues, $"{path}.units", profile.Row("units"), "units is required; a FHIR quantity without a code cannot be compared.");
        }

        string? comparator = null;
        if (!IsKnownStatus(source.MagnitudeStatus))
        {
            AddFatal(issues, $"{path}.magnitude_status", profile.Row("magnitude_status"), $"magnitude_status '{source.MagnitudeStatus}' is not one of =, <, <=, >, >=, ~.");
        }
        else if (!profile.CarriesComparator)
        {
            if (source.MagnitudeStatus is not (null or "="))
            {
                AddWarning(issues, $"{path}.magnitude_status", profile.Row("magnitude_status"), $"{profile.FhirType} has no comparator, so magnitude_status '{source.MagnitudeStatus}' was not carried.");
            }
        }
        else if (source.MagnitudeStatus == "~")
        {
            AddWarning(issues, $"{path}.magnitude_status[~]", profile.Row("magnitude_status.approximate"), "An approximate magnitude has no FHIR comparator and was not carried.");
        }
        else if (IsBoundStatus(source.MagnitudeStatus))
        {
            comparator = source.MagnitudeStatus;
        }

        if (source.Precision < -1)
        {
            AddFatal(issues, $"{path}.precision", profile.Row("precision"), $"precision {source.Precision} is below -1, the RM's 'unlimited'.");
        }

        var system = string.IsNullOrWhiteSpace(source.UnitsSystem) ? null : source.UnitsSystem;
        if (system is null && hasUnits)
        {
            AddWarning(issues, $"{path}.units_system", profile.Row("units_system"), $"units_system is absent; {Ucum} was supplied because FHIR requires a system beside a code, and comes back explicit.");
        }

        system ??= Ucum;
        JsonObject? accuracy = null;
        if (source.Accuracy is not null)
        {
            if (!TryReal(source.Accuracy, out var real))
            {
                AddFatal(issues, $"{path}.accuracy", profile.Row("accuracy"), $"accuracy must be a finite real number but was '{source.Accuracy}'.");
            }
            else if (hasUnits)
            {
                var percent = source.AccuracyIsPercent == true;
                accuracy = AccuracyExtension(real, percent ? Ucum : system, percent ? "%" : source.Units!);
                if (source.Units == "%" && source.AccuracyIsPercent is not null)
                {
                    AddWarning(
                        issues,
                        $"{path}.accuracy_is_percent[percent-unit]",
                        profile.Row("accuracy-is-percent.percent-unit"),
                        "The units are '%', so the accuracy's '%' unit cannot say whether accuracy_is_percent was set; the flag was not carried.");
                }
            }
        }
        else if (source.AccuracyIsPercent is not null)
        {
            AddWarning(issues, $"{path}.accuracy_is_percent", profile.Row("accuracy"), "accuracy_is_percent without an accuracy has nothing to qualify and was not carried.");
        }

        ReportOrderedDrops(source, path, profile.Row("normal_range"), profile.Row("other_reference_ranges"), profile.Row("normal_status"), issues);
        if (HasFatal(issues))
        {
            return null;
        }

        JsonObject json = new() { ["value"] = source.Magnitude };
        if (comparator is not null)
        {
            json["comparator"] = comparator;
        }

        // The fallback is lossless: units stay in code, so unit is only a second, readable copy of them.
        var unit = unitPolicy == QuantityUnitPolicy.FallbackToUnits && string.IsNullOrWhiteSpace(source.UnitsDisplayName)
            ? source.Units
            : source.UnitsDisplayName;
        if (unit is not null)
        {
            json["unit"] = unit;
        }

        json["system"] = system;
        json["code"] = source.Units;
        JsonArray extensions = [];
        if (source.Precision >= 0)
        {
            extensions.Add((JsonNode)PrecisionExtension(source.Precision.Value));
        }

        if (accuracy is not null)
        {
            extensions.Add((JsonNode)accuracy);
        }

        if (extensions.Count > 0)
        {
            json["extension"] = extensions;
        }

        return json;
    }

    /// <summary>
    /// The DV_QUANTITY a FHIR (Simple)Quantity at <paramref name="path"/> describes; <see langword="null"/>
    /// when a fatal issue was added.
    /// </summary>
    private static DvQuantity? ReadQuantity(JsonNode? node, string path, QuantityProfile profile, List<ConversionIssue> issues)
    {
        if (node is not JsonObject json)
        {
            AddFatal(issues, path, profile.MagnitudeRow, $"FHIR {profile.FhirType} must be a JSON object.");
            return null;
        }

        DvQuantity quantity = new();
        if (!json.TryGetPropertyValue("value", out var value))
        {
            AddFatal(issues, $"{path}.value[absent]", profile.MagnitudeRow, $"{profile.FhirType}.value is required by DV_QUANTITY.magnitude.");
        }
        else if (NumberText(value) is not { } number)
        {
            AddFatal(issues, $"{path}.value", profile.MagnitudeRow, $"{profile.FhirType}.value must be a JSON number.");
        }
        else if (ReadDouble(number, $"{path}.value", profile.MagnitudeRow, issues) is { } magnitude)
        {
            quantity.Magnitude = magnitude;
        }

        if (!json.TryGetPropertyValue("code", out var code))
        {
            AddFatal(issues, $"{path}.code[absent]", profile.Row("units"), $"{profile.FhirType}.code is required by DV_QUANTITY.units.");
        }
        else if (!TryReadString(code, out var units))
        {
            AddFatal(issues, $"{path}.code", profile.Row("units"), $"{profile.FhirType}.code must be a JSON string.");
        }
        else
        {
            quantity.Units = units;
        }

        if (json.TryGetPropertyValue("comparator", out var comparatorNode))
        {
            ReadComparator(comparatorNode, path, profile, quantity, issues);
        }

        if (json.TryGetPropertyValue("unit", out var unit))
        {
            if (TryReadString(unit, out var display))
            {
                quantity.UnitsDisplayName = display;
            }
            else
            {
                AddFatal(issues, $"{path}.unit", profile.Row("units_display_name"), $"{profile.FhirType}.unit must be a JSON string.");
            }
        }

        if (json.TryGetPropertyValue("system", out var systemNode))
        {
            if (TryReadString(systemNode, out var system))
            {
                quantity.UnitsSystem = system;
            }
            else
            {
                AddFatal(issues, $"{path}.system", profile.Row("units_system"), $"{profile.FhirType}.system must be a JSON string.");
            }
        }

        foreach (var (url, extension) in ReadExtensions(json, path, QuantityExtensions, issues))
        {
            if (url == PrecisionUrl)
            {
                quantity.Precision = ReadPrecisionExtension(extension, $"{path}.extension[quantity-precision]", profile.Row("precision"), issues);
            }
            else
            {
                ReadAccuracyExtension(extension, path, profile, quantity, issues);
            }
        }

        ReportUnknownMembers(json, path, QuantityMembers, issues);
        return HasFatal(issues) ? null : quantity;
    }

    private static void ReadComparator(JsonNode? node, string path, QuantityProfile profile, DvQuantity quantity, List<ConversionIssue> issues)
    {
        if (!profile.CarriesComparator)
        {
            AddFatal(issues, $"{path}.comparator", profile.Row("magnitude_status"), $"{profile.FhirType} does not allow a comparator.");
        }
        else if (!TryReadString(node, out var comparator) || !(IsBoundStatus(comparator) || comparator == "ad"))
        {
            AddFatal(issues, $"{path}.comparator", profile.Row("magnitude_status"), $"{profile.FhirType}.comparator must be one of <, <=, >=, >, ad.");
        }
        else if (comparator == "ad")
        {
            AddWarning(
                issues,
                $"{path}.comparator[ad]",
                "dv-quantity-to-quantity#fhir:quantity.comparator.ad",
                "Comparator 'ad' (sufficient to achieve this total) has no DV_QUANTITY form; the magnitude alone was carried.");
        }
        else
        {
            quantity.MagnitudeStatus = comparator;
        }
    }

    /// <summary>The <c>quantity-precision</c> value: a JSON integer of at least 0.</summary>
    private static int? ReadPrecisionExtension(JsonObject extension, string path, string ledgerRow, List<ConversionIssue> issues)
    {
        if (TryReadWhole(extension["valueInteger"], out var precision) && precision is >= 0 and <= int.MaxValue)
        {
            return (int)precision;
        }

        AddFatal(issues, path, ledgerRow, "The quantity-precision extension must carry a valueInteger of at least 0.");
        return null;
    }

    private static void ReadAccuracyExtension(JsonObject extension, string path, QuantityProfile profile, DvQuantity quantity, List<ConversionIssue> issues)
    {
        var accuracyPath = $"{path}.extension[quantity-accuracy]";
        if (extension["valueQuantity"] is not JsonObject accuracy || NumberText(accuracy["value"]) is not { } number)
        {
            AddWarning(issues, accuracyPath, profile.Row("accuracy"), "The quantity-accuracy extension has no numeric value with a code and was not carried.");
            return;
        }

        // Read before the code is judged, so a number no reader accepts is fatal even in an accuracy not carried.
        if (ReadDouble(number, $"{accuracyPath}.value", profile.Row("accuracy"), issues) is not { } value)
        {
            return;
        }

        if (!TryReadString(accuracy["code"], out var code))
        {
            AddWarning(issues, accuracyPath, profile.Row("accuracy"), "The quantity-accuracy extension has no numeric value with a code and was not carried.");
            return;
        }

        if (code != "%" && code != quantity.Units)
        {
            AddWarning(issues, $"{accuracyPath}.code", profile.Row("accuracy"), $"An accuracy in '{code}' is neither a percentage nor in the quantity's unit and was not carried.");
            return;
        }

        if (!TryReadString(accuracy["system"], out var system))
        {
            AddWarning(issues, $"{accuracyPath}.system", profile.Row("accuracy"), "The accuracy has no valid unit system and was not carried.");
            return;
        }

        bool isPercent = code == "%" && system == Ucum;
        bool isAbsolute = code == quantity.Units && system == (quantity.UnitsSystem ?? Ucum);
        if (!isPercent && !isAbsolute)
        {
            AddWarning(issues, $"{accuracyPath}.system", profile.Row("accuracy"), "The accuracy's system matches neither the quantity's unit nor UCUM for a percentage; the accuracy was not carried.");
            return;
        }

        quantity.Accuracy = value;
        if (isPercent && isAbsolute)
        {
            AddWarning(
                issues,
                $"{accuracyPath}[percent-unit]",
                profile.Row("accuracy-is-percent.percent-unit"),
                "The quantity's own unit is '%', so the accuracy's unit cannot say whether it is a percentage; accuracy_is_percent was left absent.");
        }
        else
        {
            quantity.AccuracyIsPercent = isPercent;
        }
    }

    private static ConversionResult<FhirValue> MoneyToFhir(DvQuantity source, ConversionOptions options)
    {
        List<ConversionIssue> issues = [];
        const string path = RmDvQuantity;
        if (!double.IsFinite(source.Magnitude))
        {
            AddFatal(issues, $"{path}.magnitude", MoneyRow + "magnitude", $"magnitude {source.Magnitude} is not a finite number.");
        }

        // Money's currency binding entails ISO 4217, but absent openEHR units_system means UCUM. Require an
        // explicit ISO 4217 system under the IG's not-iso-4217 row.
        if (source.UnitsSystem != Iso4217)
        {
            string system = source.UnitsSystem is null ? "absent (defaults to UCUM)" : $"'{source.UnitsSystem}'";
            AddFatal(issues, $"{path}.units_system", MoneyRow + "units_system.not-iso-4217", $"units_system {system} is not {Iso4217}, so the quantity is not an amount of money.");
        }

        if (source.Units is null || !CurrencyCode().IsMatch(source.Units))
        {
            AddFatal(issues, $"{path}.units", MoneyRow + "units", $"units '{source.Units}' is not an ISO 4217 currency code.");
        }

        if (source.Precision < -1)
        {
            AddFatal(issues, $"{path}.precision", MoneyRow + "precision", $"precision {source.Precision} is below -1, the RM's 'unlimited'.");
        }

        if (!IsKnownStatus(source.MagnitudeStatus))
        {
            AddFatal(issues, $"{path}.magnitude_status", MoneyRow + "magnitude_status", $"magnitude_status '{source.MagnitudeStatus}' is not one of =, <, <=, >, >=, ~.");
        }
        else if (source.MagnitudeStatus is not (null or "="))
        {
            AddWarning(issues, $"{path}.magnitude_status", MoneyRow + "magnitude_status", $"Money has no comparator, so magnitude_status '{source.MagnitudeStatus}' was not carried.");
        }

        if (source.Accuracy is not null || source.AccuracyIsPercent is not null)
        {
            AddWarning(issues, $"{path}.accuracy", MoneyRow + "accuracy", "Money has no accuracy, so accuracy and accuracy_is_percent were not carried.");
        }

        ReportOrderedDrops(source, path, MoneyRow + "normal_range", MoneyRow + "other_reference_ranges", MoneyRow + "normal_status", issues);
        return FhirOutcome(FhirMoney, options, issues, () =>
        {
            JsonObject json = new() { ["value"] = source.Magnitude };
            if (source.Precision >= 0)
            {
                json["_value"] = new JsonObject { ["extension"] = new JsonArray(PrecisionExtension(source.Precision.Value)) };
            }

            json["currency"] = source.Units;
            if (source.UnitsDisplayName is not null)
            {
                // IG row units_display_name: rendered-value declares code among its contexts, so it sits on _currency.
                json["_currency"] = new JsonObject
                {
                    ["extension"] = new JsonArray(new JsonObject { ["url"] = RenderedValueUrl, ["valueString"] = source.UnitsDisplayName }),
                };
            }

            return json;
        });
    }

    private static ConversionResult<object> MoneyToOpenEhr(FhirValue source)
    {
        List<ConversionIssue> issues = [];
        if (source.Value is not JsonObject json)
        {
            return Malformed(source, MoneyRow + "magnitude", "a JSON object");
        }

        DvQuantity quantity = new() { UnitsSystem = Iso4217 };
        if (!json.TryGetPropertyValue("value", out var value))
        {
            AddFatal(issues, "Money.value[absent]", MoneyRow + "magnitude", "Money.value is required by DV_QUANTITY.magnitude.");
        }
        else if (NumberText(value) is not { } number)
        {
            AddFatal(issues, "Money.value", MoneyRow + "magnitude", "Money.value must be a JSON number.");
        }
        else if (ReadDouble(number, "Money.value", MoneyRow + "magnitude", issues) is { } magnitude)
        {
            quantity.Magnitude = magnitude;
        }

        if (!json.TryGetPropertyValue("currency", out var currency))
        {
            AddFatal(issues, "Money.currency[absent]", MoneyRow + "units", "Money.currency is required by DV_QUANTITY.units.");
        }
        else if (!TryReadString(currency, out var code) || !CurrencyCode().IsMatch(code))
        {
            AddFatal(issues, "Money.currency", MoneyRow + "units", "Money.currency must be an ISO 4217 currency code.");
        }
        else
        {
            quantity.Units = code;
        }

        foreach (var (url, extension) in ReadPrimitiveExtensions(json, "_value", PrecisionUrl, issues))
        {
            quantity.Precision = ReadPrecisionExtension(extension, $"Money._value.extension[{ExtensionName(url)}]", MoneyRow + "precision", issues);
        }

        foreach (var (_, extension) in ReadPrimitiveExtensions(json, "_currency", RenderedValueUrl, issues))
        {
            if (TryReadString(extension["valueString"], out var display))
            {
                quantity.UnitsDisplayName = display;
            }
            else
            {
                AddFatal(issues, "Money._currency.extension[rendered-value]", MoneyRow + "units_display_name", "The rendered-value extension must carry a valueString.");
            }
        }

        ReportUnknownMembers(json, FhirMoney, MoneyMembers, issues);
        return Outcome<object>(issues, () => quantity);
    }

    /// <summary>The extensions with <paramref name="url"/> on Money's <c>_{member}</c> element; anything else there is reported as dropped.</summary>
    private static List<(string Url, JsonObject Extension)> ReadPrimitiveExtensions(JsonObject money, string member, string url, List<ConversionIssue> issues)
    {
        var path = $"{FhirMoney}.{member}";
        if (!money.TryGetPropertyValue(member, out var node))
        {
            return [];
        }

        if (node is not JsonObject element)
        {
            AddWarning(issues, path, ledgerRow: null, $"FHIR {path} is not an element and was not carried.");
            return [];
        }

        var extensions = ReadExtensions(element, path, [url], issues);
        ReportUnknownMembers(element, path, ["extension"], issues);
        return extensions;
    }

    [GeneratedRegex("^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyCode();

    /// <summary>
    /// The ledger rows of one FHIR quantity profile. The SimpleQuantity mapping has rows of its own only for
    /// the magnitude (<c>value</c>) and the refused status; its other fields map as DV_QUANTITY to Quantity
    /// and cite those rows.
    /// </summary>
    private sealed record QuantityProfile(string FhirType, string MagnitudeRow, string StatusRow, bool CarriesComparator)
    {
        public string Row(string name) => name == "magnitude_status" ? StatusRow : QuantityRow + name;
    }
}
