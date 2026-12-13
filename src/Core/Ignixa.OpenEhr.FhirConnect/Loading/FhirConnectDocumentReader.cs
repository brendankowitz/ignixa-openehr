// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Reads and validates one FHIR Connect file on its own: limits, YAML, grammar, document type, schema,
/// rejected features, then the typed model. A file with any fatal issue is rejected as a whole (no
/// document) and every issue found is returned. Cross-file resolution (extends, slots, contexts,
/// extension merge) is not done here.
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

        var grammarSupported = FeatureScanner.CheckGrammar(root, issues);
        var kind = ReadKind(root, issues);
        if (kind is null)
        {
            return Rejected(issues);
        }

        if (kind != FhirConnectDocumentKind.Context)
        {
            NormalizeNullMappings(root, issues);
        }

        var violations = SchemaValidator.Validate(root, kind == FhirConnectDocumentKind.Context ? FhirConnectSchema.Context : FhirConnectSchema.Model);
        var reportedFeatureKeys = FeatureScanner.Scan(root, issues);
        var reportedViolations = 0;
        foreach (var violation in violations.Where(v => !IsSubsumedByFeature(v, reportedFeatureKeys)))
        {
            issues.Fatal(violation.Code, violation.Pointer, violation.Message);
            reportedViolations++;
        }

        // The typed model relies on the schema-checked shape, so it is only built from a schema-valid tree
        // of the supported grammar. Feature issues do not change the shape, so typed checks still run then.
        var document = grammarSupported && reportedViolations == 0 ? new DocumentMapper(issues, options).Map(root, kind.Value) : null;
        if (document is ModelDocument model && !issues.HasFatal)
        {
            ForwardTargetValidator.CheckDocument(model, yaml.Document.Positions, issues);
        }

        return new DocumentReadResult(issues.HasFatal ? null : document, issues.ToList())
        {
            Positions = yaml.Document.Positions,
            Declared = DeclaredName(root) is { } name ? (kind.Value, name) : null,
        };
    }

    private static string? DeclaredName(JsonObject root) =>
        root["metadata"] is JsonObject metadata && metadata["name"] is JsonValue name && name.GetValueKind() == JsonValueKind.String
            ? name.GetValue<string>()
            : null;

    /// <summary>
    /// The pinned schema forbids the rejected feature keys (link, mappingCode, conceptmap) on a mapping, so the
    /// same key would be reported twice. Only an unknown-key error for exactly a key reported as a feature (same
    /// pointer, same key) is merged; every other schema error is kept.
    /// </summary>
    private static bool IsSubsumedByFeature(SchemaViolation violation, IReadOnlySet<(string Pointer, string Key)> reportedFeatureKeys) =>
        violation.UnknownKey is { } key && reportedFeatureKeys.Contains((violation.Pointer, key));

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

    /// <summary>
    /// mapping-lib models with nothing mapped yet write <c>mappings:</c> with no items, which YAML reads as null and the
    /// pinned schema rejects. That is tolerated: the key is read as an empty list, with a warning at the key.
    /// </summary>
    private static void NormalizeNullMappings(JsonObject root, IssueCollector issues)
    {
        if (root.TryGetPropertyValue("mappings", out var mappings) && mappings is null)
        {
            root["mappings"] = new JsonArray();
            issues.Warning(FhirConnectIssueCodes.Normalized, "/mappings", "'mappings' has no items; read as an empty list");
        }
    }

    private static DocumentReadResult Rejected(IssueCollector issues) => new(null, issues.ToList());
}
