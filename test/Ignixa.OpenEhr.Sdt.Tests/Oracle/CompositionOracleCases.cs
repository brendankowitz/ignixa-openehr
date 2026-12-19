// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Loads the EHRbase 2.39.0 composition readbacks (<c>vendor/ehrbase-oracle/captures/compositions</c> for stack A,
/// <c>captures/variants/compositions</c> for stack C, linked under <c>ehrbase-oracle/</c> in the test output) and pairs
/// each case with its OPT through the capture's own upload logs (<see cref="OracleCases.UploadRecords"/> for stack A,
/// <c>variants/uploads.json</c> for stack C). A case is a triple when the summary records 200 for <c>read:JSON</c>,
/// <c>read:FLAT</c> and <c>read:STRUCTURED</c>.
/// </summary>
internal static class CompositionOracleCases
{
    public const string StackA = "A";
    public const string StackC = "C";

    private static readonly string[] Reads = ["read:JSON", "read:FLAT", "read:STRUCTURED"];
    private static readonly string[] TripleFiles = ["canonical.json", "flat.json", "structured.json"];

    /// <summary>The case root of <paramref name="stack"/> under the test output directory.</summary>
    public static string Root(string stack) => stack switch
    {
        StackA => OracleCases.CaptureRoot + "/compositions",
        StackC => OracleCases.CaptureRoot + "/variants/compositions",
        _ => throw new ArgumentOutOfRangeException(nameof(stack), stack, "Unknown stack."),
    };

    /// <summary>Every row of the stack's <c>summary.json</c>.</summary>
    public static IReadOnlyList<JsonObject> Rows(string stack) =>
        [.. Json(Root(stack) + "/summary.json")["fixtures"]!.AsArray().Select(row => row!.AsObject())];

    /// <summary>The summary rows whose three reads all answered 200.</summary>
    public static IReadOnlyList<JsonObject> TripleRows(string stack) =>
        [.. Rows(stack).Where(row => Reads.All(read => row[read]?.GetValue<int>() == 200))];

    /// <summary>The case directories present in the test output that hold all three readback files, in ordinal order.</summary>
    public static IReadOnlyList<string> TripleDirectories(string stack) =>
    [
        .. Directory.EnumerateDirectories(Path.Combine([AppContext.BaseDirectory, .. Root(stack).Split('/')]))
            .Where(directory => TripleFiles.All(file => File.Exists(Path.Combine(directory, file))))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Loads the triples of <paramref name="stack"/>, each paired with the OPT that held its template id.</summary>
    public static IReadOnlyList<CompositionOracleCase> Load(string stack) => [.. TripleRows(stack).Select(row => Load(stack, row))];

    /// <summary>Loads the triples of both stacks, stack A first.</summary>
    public static IReadOnlyList<CompositionOracleCase> LoadAll() => [.. Load(StackA), .. Load(StackC)];

    /// <summary>
    /// Returns what is wrong with the pairing of <paramref name="oracleCase"/>, or <see langword="null"/> when its OPT is
    /// the exact bytes the upload log recorded and our generated template id is the case's and the upload's template id.
    /// </summary>
    public static string? ProvenanceFailure(CompositionOracleCase oracleCase) =>
        OracleCases.ProvenanceFailure(
            oracleCase.ToString(),
            oracleCase.OptFile,
            WebTemplateTrees.Generate(oracleCase.OptFile).TemplateId,
            oracleCase.Sha256,
            oracleCase.TemplateId);

    private static CompositionOracleCase Load(string stack, JsonObject row)
    {
        string caseId = row["case"]!.GetValue<string>();
        string templateId = row["template_id"]!.GetValue<string>();
        (string optFile, string sha256, string uploadTemplateId) = stack == StackA ? Primary(templateId) : Variant(row["template_opt"]!.GetValue<string>());
        if (uploadTemplateId != templateId)
        {
            throw new InvalidOperationException($"{stack} {caseId}: the summary's template_id '{templateId}' is not the upload's '{uploadTemplateId}'.");
        }

        return new CompositionOracleCase(stack, caseId, row["source"]!.GetValue<string>(), templateId, optFile, sha256, Root(stack) + "/" + caseId);
    }

    /// <summary>Stack A: the single upload with role <c>primary</c> for the template id.</summary>
    private static (string OptFile, string Sha256, string TemplateId) Primary(string templateId)
    {
        var primary = OracleCases.UploadRecords().Single(upload => upload.Role == "primary" && upload.TemplateId == templateId);
        return (primary.OptFile, primary.Sha256, primary.TemplateId);
    }

    /// <summary>Stack C: the variant upload whose source is exactly the case's <c>template_opt</c>.</summary>
    private static (string OptFile, string Sha256, string TemplateId) Variant(string templateOpt)
    {
        var upload = Json(OracleCases.CaptureRoot + "/variants/uploads.json")["uploads"]!.AsArray()
            .Select(entry => entry!.AsObject())
            .Single(entry => entry["source"]!.GetValue<string>() == templateOpt);
        return (OracleCases.OptFile(templateOpt), upload["sha256"]!.GetValue<string>(), upload["template_id"]!.GetValue<string>());
    }

    private static JsonNode Json(string relativePath) => JsonNode.Parse(OptFixtures.Text(relativePath))!;
}
