// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_IDENTIFIER against the FHIR <c>Identifier</c> (IG mapping <c>dv-identifier-to-identifier</c>).
/// </summary>
/// <remarks>
/// <c>id</c> is <c>value</c> and <c>issuer</c> is <c>system</c>. A DV_IDENTIFIER <c>type</c> or <c>assigner</c> is one
/// string; it is read as <c>system::code</c> split on the last <c>::</c>, and a string with no system takes a
/// placeholder system under <c>http://openehr.org/identifier/</c> that inbound strips again. An issuer that is
/// not a URI is escaped under the same namespace, because <c>Identifier.system</c> is a URI.
/// </remarks>
public sealed partial class DataTypeConverter
{
    private const string FhirIdentifier = "Identifier";
    private const string RmDvIdentifier = "DV_IDENTIFIER";

    private const string IdentifierNamespace = "http://openehr.org/identifier/";
    private const string IdentifierTypeSystem = IdentifierNamespace + "type";
    private const string IdentifierAssignerSystem = IdentifierNamespace + "assigner";
    private const string SystemCodeSeparator = "::";

    private const string IdentifierIdRow = "dv-identifier-to-identifier#dv-identifier.id";
    private const string IdentifierIssuerRow = "dv-identifier-to-identifier#dv-identifier.issuer";
    private const string IdentifierTypeRow = "dv-identifier-to-identifier#dv-identifier.type";
    private const string IdentifierAssignerRow = "dv-identifier-to-identifier#dv-identifier.assigner";
    private const string IdentifierUseRow = "dv-identifier-to-identifier#fhir:identifier.use";
    private const string IdentifierPeriodRow = "dv-identifier-to-identifier#fhir:identifier.period";

    private static readonly string[] IdentifierMembers = ["use", "type", "system", "value", "period", "assigner"];
    private static readonly string[] IdentifierTypeMembers = ["coding"];
    private static readonly string[] IdentifierCodingMembers = ["system", "code"];
    private static readonly string[] IdentifierAssignerMembers = ["identifier"];
    private static readonly string[] IdentifierAssignerIdentifierMembers = ["system", "value"];

    private static ConversionResult<FhirValue> IdentifierToFhir(DvIdentifier source, ConversionOptions options)
    {
        const string path = RmDvIdentifier;
        List<ConversionIssue> issues = [];
        if (string.IsNullOrEmpty(source.Id))
        {
            AddFatal(issues, $"{path}.id", IdentifierIdRow, "DV_IDENTIFIER.id is required and must not be empty.");
        }

        if (!string.IsNullOrEmpty(source.Issuer) && IsPlainUri(source.Issuer) && source.Issuer.StartsWith(IdentifierNamespace, StringComparison.Ordinal))
        {
            AddWarning(
                issues,
                $"{path}.issuer",
                IdentifierIssuerRow,
                $"The issuer is a literal URI under {IdentifierNamespace}, the namespace that escapes non-URI issuers; it is carried as it is, but converting back strips the namespace, so it cannot be told apart from a free-text issuer.");
        }

        return FhirOutcome(FhirIdentifier, options, issues, () =>
        {
            JsonObject identifier = [];
            if (!string.IsNullOrEmpty(source.Type))
            {
                var (system, code) = SplitSystemCode(source.Type, IdentifierTypeSystem);
                JsonObject coding = new() { ["system"] = system, ["code"] = code };
                identifier["type"] = new JsonObject { ["coding"] = new JsonArray((JsonNode)coding) };
            }

            if (!string.IsNullOrEmpty(source.Issuer))
            {
                identifier["system"] = IsPlainUri(source.Issuer)
                    ? source.Issuer
                    : IdentifierNamespace + Uri.EscapeDataString(source.Issuer);
            }

            identifier["value"] = source.Id;
            if (!string.IsNullOrEmpty(source.Assigner))
            {
                var (system, value) = SplitSystemCode(source.Assigner, IdentifierAssignerSystem);
                identifier["assigner"] = new JsonObject { ["identifier"] = new JsonObject { ["system"] = system, ["value"] = value } };
            }

            return identifier;
        });
    }

    private static ConversionResult<object> IdentifierToOpenEhr(FhirValue source)
    {
        const string path = FhirIdentifier;
        if (source.Value is not JsonObject json)
        {
            return Fatal<object>(path, ledgerRow: null, $"FHIR Identifier must be a JSON object but was {JsonKind(source)}.");
        }

        List<ConversionIssue> issues = [];
        ReportUnknownMembers(json, path, IdentifierMembers, issues);
        TryReadOptionalString(json, "system", $"{path}.system", IdentifierIssuerRow, issues, out var system);
        if (system is { Length: 0 })
        {
            AddWarning(issues, $"{path}.system", IdentifierIssuerRow, "FHIR Identifier.system is empty; it was not carried as DV_IDENTIFIER.issuer.");
        }

        var valueValid = TryReadOptionalString(json, "value", $"{path}.value", IdentifierIdRow, issues, out var value);
        if (valueValid && value is null)
        {
            AddFatal(issues, $"{path}.value[absent]", IdentifierIdRow, "The Identifier has no value to become DV_IDENTIFIER.id.");
        }
        else if (valueValid && value!.Length == 0)
        {
            AddFatal(issues, $"{path}.value", IdentifierIdRow, "FHIR Identifier.value must not be empty.");
        }

        if (json.ContainsKey("use"))
        {
            AddWarning(issues, $"{path}.use", IdentifierUseRow, "openEHR has no counterpart for Identifier.use; it was not carried.");
        }

        if (json.ContainsKey("period"))
        {
            AddWarning(issues, $"{path}.period", IdentifierPeriodRow, "openEHR has no counterpart for Identifier.period; it was not carried.");
        }

        var type = IdentifierTypeOf(json, issues);
        var assigner = IdentifierAssignerOf(json, issues);
        return Outcome<object>(issues, () => new DvIdentifier
        {
            Id = value,
            Issuer = string.IsNullOrEmpty(system) ? null
                : system.StartsWith(IdentifierNamespace, StringComparison.Ordinal) ? Uri.UnescapeDataString(system[IdentifierNamespace.Length..])
                : system,
            Type = type,
            Assigner = assigner,
        });
    }

    /// <summary>
    /// The <c>type</c> as <c>system::code</c>: the user-selected coding, else the first. One warning covers
    /// everything it leaves out (other codings, <c>text</c>, version, display, extensions).
    /// </summary>
    private static string? IdentifierTypeOf(JsonObject identifier, List<ConversionIssue> issues)
    {
        const string path = FhirIdentifier + ".type";
        if (!identifier.TryGetPropertyValue("type", out var node))
        {
            return null;
        }

        if (node is not JsonObject concept)
        {
            AddFatal(issues, path, IdentifierTypeRow, "FHIR Identifier.type must be a JSON object.");
            return null;
        }

        var dropped = concept.Any(member => !IdentifierTypeMembers.Contains(member.Key));
        string? result = null;
        if (concept["coding"] is JsonArray { Count: > 0 } codings)
        {
            dropped |= codings.Count > 1;
            if (codings.Any(entry => entry is not JsonObject))
            {
                AddFatal(issues, $"{path}.coding", IdentifierTypeRow, "Every entry of FHIR Identifier.type.coding must be a JSON object.");
                return null;
            }

            var coding = codings.Cast<JsonObject>().FirstOrDefault(IsUserSelected) ?? (JsonObject)codings[0]!;
            dropped |= coding.Any(member => !IdentifierCodingMembers.Contains(member.Key));
            var valid = TryReadOptionalString(coding, "system", $"{path}.coding.system", IdentifierTypeRow, issues, out var system);
            valid &= TryReadOptionalString(coding, "code", $"{path}.coding.code", IdentifierTypeRow, issues, out var code);
            if (!valid)
            {
                return null;
            }

            result = string.IsNullOrEmpty(code) ? null : JoinSystemCode(system, code, IdentifierTypeSystem);
            if (!string.IsNullOrEmpty(code))
            {
                WarnIfSeparatorInCode(code, $"{path}.coding.code", IdentifierTypeRow, issues);
            }
        }

        if (result is null || dropped)
        {
            AddWarning(issues, path, IdentifierTypeRow, "DV_IDENTIFIER.type holds one coding's system and code only; the rest of Identifier.type was not carried.");
        }

        return result;
    }

    /// <summary>
    /// The <c>assigner</c> as <c>system::value</c>, from <c>assigner.identifier</c>. A DV_IDENTIFIER names its
    /// assigner by identifier only, so a reference, display or type is reported as not carried.
    /// </summary>
    private static string? IdentifierAssignerOf(JsonObject identifier, List<ConversionIssue> issues)
    {
        const string path = FhirIdentifier + ".assigner";
        if (!identifier.TryGetPropertyValue("assigner", out var node))
        {
            return null;
        }

        if (node is not JsonObject assigner)
        {
            AddFatal(issues, path, IdentifierAssignerRow, "FHIR Identifier.assigner must be a JSON object.");
            return null;
        }

        var dropped = assigner.Any(member => !IdentifierAssignerMembers.Contains(member.Key));
        string? result = null;
        if (assigner["identifier"] is JsonObject inner)
        {
            dropped |= inner.Any(member => !IdentifierAssignerIdentifierMembers.Contains(member.Key));
            var valid = TryReadOptionalString(inner, "system", $"{path}.identifier.system", IdentifierAssignerRow, issues, out var system);
            valid &= TryReadOptionalString(inner, "value", $"{path}.identifier.value", IdentifierAssignerRow, issues, out var value);
            if (!valid)
            {
                return null;
            }

            result = string.IsNullOrEmpty(value) ? null : JoinSystemCode(system, value, IdentifierAssignerSystem);
            if (!string.IsNullOrEmpty(value))
            {
                WarnIfSeparatorInCode(value, $"{path}.identifier.value", IdentifierAssignerRow, issues);
            }
        }

        if (result is null || dropped)
        {
            AddWarning(issues, path, IdentifierAssignerRow, "DV_IDENTIFIER.assigner holds the assigner's identifier system and value only; the rest of Identifier.assigner was not carried.");
        }

        return result;
    }

    private static bool IsUserSelected(JsonObject coding) =>
        coding["userSelected"] is JsonValue value && value.TryGetValue<bool>(out var selected) && selected;

    /// <summary>Splits on the last <c>::</c>; text with no usable system part keeps the whole string under <paramref name="placeholderSystem"/>.</summary>
    private static (string System, string Code) SplitSystemCode(string text, string placeholderSystem)
    {
        var at = text.LastIndexOf(SystemCodeSeparator, StringComparison.Ordinal);
        return at > 0 && at + SystemCodeSeparator.Length < text.Length
            ? (text[..at], text[(at + SystemCodeSeparator.Length)..])
            : (placeholderSystem, text);
    }

    /// <summary>The inverse of <see cref="SplitSystemCode"/>: no <c>::</c> prefix for an absent or placeholder system.</summary>
    private static string JoinSystemCode(string? system, string code, string placeholderSystem) =>
        string.IsNullOrEmpty(system) || system == placeholderSystem ? code : $"{system}{SystemCodeSeparator}{code}";

    /// <summary>
    /// A code that itself holds <c>::</c> is carried as it is, but the joined string splits on its last <c>::</c>
    /// and so would not convert back to the same system and code.
    /// </summary>
    private static void WarnIfSeparatorInCode(string code, string path, string ledgerRow, List<ConversionIssue> issues)
    {
        if (code.Contains(SystemCodeSeparator, StringComparison.Ordinal))
        {
            AddWarning(issues, path, ledgerRow, $"The value contains '{SystemCodeSeparator}', so the system::code string would split differently on the way back; the system and code do not round-trip.");
        }
    }

    /// <summary>A scheme-qualified value that needs no percent-encoding: usable as FHIR <c>Identifier.system</c> as it is.</summary>
    private static bool IsPlainUri(string text) => SchemePattern().IsMatch(text) && EncodePlainText(text) == text;
}
