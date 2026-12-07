// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// DV_PARSABLE to the FHIR <c>string</c> primitive (IG mapping <c>dv-parsable-to-string</c>), outbound only: the
/// parsable text becomes the string and <c>formalism</c>, which says how to parse it, has nowhere to go. Nothing
/// in a FHIR string names a formalism, so a string never becomes a DV_PARSABLE.
/// </summary>
public sealed partial class DataTypeConverter
{
    private const string RmDvParsable = "DV_PARSABLE";

    private const string ParsableValueRow = "dv-parsable-to-string#dv-parsable.value";
    private const string ParsableValueEmptyRow = "dv-parsable-to-string#dv-parsable.value.empty";
    private const string ParsableFormalismRow = "dv-parsable-to-string#dv-parsable.formalism";
    private const string ParsableLanguageRow = "dv-parsable-to-string#dv-parsable.language";
    private const string ParsableCharsetRow = "dv-parsable-to-string#dv-parsable.charset";

    private static ConversionResult<FhirValue> ParsableToFhir(DvParsable source, ConversionOptions options)
    {
        const string path = RmDvParsable;
        List<ConversionIssue> issues = [];
        JsonArray extensions = [];

        // FHIR forbids an empty string.
        if (string.IsNullOrEmpty(source.Value))
        {
            AddFatal(issues, $"{path}.value[empty]", ParsableValueEmptyRow, "DV_PARSABLE.value is required and must not be empty.");
        }

        if (source.Formalism is not null)
        {
            AddWarning(issues, $"{path}.formalism", ParsableFormalismRow, "A FHIR string cannot say how it is to be parsed; formalism was not carried.");
        }

        if (source.Language is { } language)
        {
            if (string.IsNullOrEmpty(language.CodeString))
            {
                AddWarning(issues, $"{path}.language", ParsableLanguageRow, "DV_PARSABLE.language has no code_string; it was not carried.");
            }
            else
            {
                extensions.Add((JsonNode)new JsonObject { ["url"] = LanguageUrl, ["valueCode"] = language.CodeString });
                AddWarning(issues, $"{path}.language.terminology_id", ParsableLanguageRow, "The language extension holds a BCP 47 tag only; terminology_id was not carried.");
            }
        }

        if (source.Charset is not null)
        {
            AddWarning(issues, $"{path}.charset", ParsableCharsetRow, "FHIR text is always Unicode; charset was not carried.");
        }

        return Outcome(issues, () => new FhirValue(
            FhirString,
            options.FhirVersion,
            JsonValue.Create(source.Value!),
            extensions.Count > 0 ? new JsonObject { ["extension"] = extensions } : null));
    }

    private static ConversionResult<object> ParsableToOpenEhr(FhirValue source) =>
        Fatal<object>(
            $"{source.FhirType}.value",
            ParsableValueRow,
            "A FHIR string does not say which formalism it is written in, so it cannot become a DV_PARSABLE.");
}
