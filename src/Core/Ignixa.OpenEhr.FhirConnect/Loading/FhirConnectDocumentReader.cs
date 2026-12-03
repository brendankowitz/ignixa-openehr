// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Reads and validates one FHIR Connect file on its own: limits, YAML, document type, then the typed
/// model. A file with any fatal issue is rejected as a whole (no document) and every issue found is
/// returned. Cross-file resolution (extends, slots, contexts, extension merge) is not done here.
/// </summary>
internal static class FhirConnectDocumentReader
{
    public static DocumentReadResult Read(FhirConnectSource source, FhirConnectLoadOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);

        var yaml = SafeYamlReader.Read(source.Path, source.Content, options);
        if (!yaml.Succeeded)
        {
            return new DocumentReadResult(null, [yaml.Failure]);
        }

        var issues = new IssueCollector(source.Path, yaml.Document.Positions);
        if (yaml.Document.Root is not JsonObject root)
        {
            issues.Fatal(FhirConnectIssueCodes.Schema, string.Empty, "the document root must be a YAML mapping");
            return Rejected(issues);
        }

        var kind = ReadKind(root, issues);
        if (kind is null)
        {
            return Rejected(issues);
        }

        var violations = SchemaValidator.Validate(root, kind == FhirConnectDocumentKind.Context ? FhirConnectSchema.Context : FhirConnectSchema.Model);
        foreach (var violation in violations)
        {
            issues.Fatal(violation.Code, violation.Pointer, violation.Message);
        }

        // The typed model relies on the schema-checked shape, so it is only built from a schema-valid tree.
        var document = violations.Count == 0 ? new DocumentMapper(issues).Map(root, kind.Value) : null;
        return new DocumentReadResult(issues.HasFatal ? null : document, issues.ToList());
    }

    private static FhirConnectDocumentKind? ReadKind(JsonObject root, IssueCollector issues)
    {
        var type = root["type"] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
        switch (type)
        {
            case "model":
                return FhirConnectDocumentKind.Model;
            case "extension":
                return FhirConnectDocumentKind.Extension;
            case "context":
                return FhirConnectDocumentKind.Context;
            default:
                issues.Fatal(FhirConnectIssueCodes.Schema, "/type", "'type' must be model, extension or context");
                return null;
        }
    }

    private static DocumentReadResult Rejected(IssueCollector issues) => new(null, issues.ToList());
}
