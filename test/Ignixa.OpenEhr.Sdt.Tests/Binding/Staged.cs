// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>Stages FLAT and STRUCTURED documents and renders the staged tree as literal lines.</summary>
internal static class Staged
{
    public const string ObsEva = "cnf/valid_templates/minimal_entry_combination/obs_eva.opt";
    public const string ObsAct = "cnf/valid_templates/minimal_entry_combination/obs_act.opt";
    public const string ObsInst = "cnf/valid_templates/minimal_entry_combination/obs_inst.opt";

    public static StagedOutcome Flat(WebTemplate template, string json, SdtFormatOptions? options = null) =>
        Run(json, element => SdtStaging.Flat(element, template, options));

    public static StagedOutcome Structured(WebTemplate template, string json, SdtFormatOptions? options = null) =>
        Run(json, element => SdtStaging.Structured(element, template, options));

    /// <summary>Stages <paramref name="json"/> as FLAT and returns the rendered tree, failing with the issue if it was refused.</summary>
    public static string[] FlatLines(WebTemplate template, string json, SdtFormatOptions? options = null) => Flat(template, json, options).Accepted();

    public static string[] StructuredLines(WebTemplate template, string json, SdtFormatOptions? options = null) => Structured(template, json, options).Accepted();

    public static SdtIssue FlatRefusal(WebTemplate template, string json, SdtFormatOptions? options = null) => Flat(template, json, options).Refused();

    public static SdtIssue StructuredRefusal(WebTemplate template, string json, SdtFormatOptions? options = null) => Structured(template, json, options).Refused();

    /// <summary>An error issue with a fixed message; <paramref name="kind"/>, span and ordinal as given.</summary>
    public static SdtIssue Issue(string code, string message, string path = "/", SdtIssueKind? kind = null, (int Start, int Length)? span = null, int? ordinal = null) =>
        new(path, code, message, SdtIssueSeverity.Error, kind, span is { } s ? new SdtSpan(s.Start, s.Length) : null, ordinal);

    public static SdtIssue Limit(string code, int? ordinal = null, (int Start, int Length)? span = null) =>
        Issue(code, "Format limit exceeded.", "/", SdtIssueKind.Limit, span, ordinal);

    private static StagedOutcome Run(string json, Func<JsonElement, SdtStagingResult> stage)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        SdtStagingResult result = stage(document.RootElement);
        return new StagedOutcome(result.Issue, result.Document is { } staged ? Render(staged) : null, result.Ledger);
    }

    private static string[] Render(SdtStagedDocument document)
    {
        var lines = new List<string>();
        Render(document.Root, 0, lines);
        lines.AddRange(document.Context.Select(field => "ctx " + field.Key + " " + field.Value.GetRawText()));
        return [.. lines];
    }

    private static void Render(SdtStagedObject staged, int depth, List<string> lines)
    {
        string indent = new(' ', 2 * depth);
        string step = staged.Step is { } route ? route.Attribute + (route.Predicate is { } predicate ? "[" + predicate + "]" : string.Empty) : "/";
        string index = staged.Index is { } occurrence ? ":" + occurrence.ToString(CultureInfo.InvariantCulture) : string.Empty;
        string node = staged.Role == SdtStagedObjectRole.Occurrence ? " " + staged.Node!.Id : string.Empty;
        lines.Add($"{indent}{staged.Role} {step}{index} {staged.RmType}{node}");
        foreach (SdtStagedField field in staged.Fields)
        {
            lines.Add($"{indent}  = {(field.Address.Key.Length == 0 ? "@" : field.Address.Key)} {field.Value.GetRawText()}");
        }

        foreach (SdtStagedObject child in staged.Children)
        {
            Render(child, depth + 1, lines);
        }
    }
}
