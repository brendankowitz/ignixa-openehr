// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// The EHRbase 2.39.0 composition captures (<c>vendor/ehrbase-oracle/captures/compositions</c> for stack A and
/// <c>captures/variants/compositions</c> for stack C, under <c>ehrbase-oracle/</c> in the test output), paired with their
/// OPTs as the Sdt oracle tests pair them (<c>CompositionOracleCases</c> in Ignixa.OpenEhr.Sdt.Tests): a stack A case
/// with the single <c>primary</c> upload of its template id in <c>templates/uploads.json</c>, a stack C case with the
/// variant upload whose source is its <c>template_opt</c>. A case is accepted when the summary records 204 for its
/// create; EHRbase then answered all three readbacks.
/// </summary>
public static class OracleCompositionCases
{
    public const string StackA = "A";
    public const string StackC = "C";

    private const string Root = "ehrbase-oracle";
    private const string SourcePrefix = "openehr-cnf-templates/";

    /// <summary>Every summary row of <paramref name="stack"/>.</summary>
    public static IReadOnlyList<JsonObject> Rows(string stack) =>
        [.. Json(CasesRoot(stack) + "/summary.json")["fixtures"]!.AsArray().Select(row => row!.AsObject())];

    /// <summary>The cases of <paramref name="stack"/> EHRbase accepted on create, in summary order.</summary>
    public static IReadOnlyList<OracleCompositionCase> Accepted(string stack) =>
        [.. Rows(stack).Where(row => row["create"]!.GetValue<int>() == 204).Select(row => Case(stack, row))];

    /// <summary>The CNF OPTs (<see cref="CnfFixtures"/> names) of the stack A primary uploads, in upload order.</summary>
    public static IReadOnlyList<string> PrimaryTemplates() =>
        [.. Uploads(Root + "/templates/uploads.json").Where(upload => upload["role"]!.GetValue<string>() == "primary").Select(upload => Template(upload))];

    /// <summary>The CNF OPTs of the stack C variant uploads the accepted stack C cases name, in ordinal order.</summary>
    public static IReadOnlyList<string> VariantTemplates() =>
        [.. Accepted(StackC).Select(c => c.Template).Distinct().Order(StringComparer.Ordinal)];

    private static OracleCompositionCase Case(string stack, JsonObject row)
    {
        string caseId = row["case"]!.GetValue<string>();
        string templateId = row["template_id"]!.GetValue<string>();
        JsonObject upload = stack == StackA
            ? Uploads(Root + "/templates/uploads.json").Single(u => u["role"]!.GetValue<string>() == "primary" && u["template_id"]!.GetValue<string>() == templateId)
            : Uploads(Root + "/variants/uploads.json").Single(u => u["source"]!.GetValue<string>() == row["template_opt"]!.GetValue<string>());
        upload["template_id"]!.GetValue<string>().ShouldBe(templateId, $"{stack} {caseId}: the upload's template id");
        return new OracleCompositionCase(stack, caseId, templateId, Template(upload), CasesRoot(stack) + "/" + caseId);
    }

    private static string CasesRoot(string stack) => stack switch
    {
        StackA => Root + "/compositions",
        StackC => Root + "/variants/compositions",
        _ => throw new ArgumentOutOfRangeException(nameof(stack), stack, "Unknown stack."),
    };

    private static string Template(JsonObject upload)
    {
        string source = upload["source"]!.GetValue<string>();
        source.ShouldStartWith(SourcePrefix);
        return source[SourcePrefix.Length..];
    }

    private static IEnumerable<JsonObject> Uploads(string file) => Json(file)["uploads"]!.AsArray().Select(upload => upload!.AsObject());

    private static JsonNode Json(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. file.Split('/')])))!;
}
