// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// Loads the EHRbase 2.39.0 web template captures (<c>vendor/ehrbase-oracle</c>, linked under <c>ehrbase-oracle/</c>
/// in the test output) and pairs each with its CNF OPT through the capture's own upload log (<c>uploads.json</c>):
/// every upload that EHRbase answered with a web template names its source OPT and its capture file.
/// </summary>
internal static class OracleCases
{
    public const string CaptureRoot = "ehrbase-oracle";

    private const string SourcePrefix = "openehr-cnf-templates/";

    /// <summary>
    /// Returns the (source OPT, capture file) pairs of the upload log, both relative to the test output directory, with
    /// the <c>sha256</c> of the OPT bytes and the <c>template_id</c> that EHRbase recorded for the upload.
    /// </summary>
    public static IReadOnlyList<(string OptFile, string CaptureFile, string Sha256, string TemplateId)> Uploads()
    {
        var log = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CaptureRoot, "templates", "uploads.json")))!;
        return
        [
            .. log["uploads"]!.AsArray()
                .Select(upload => upload!.AsObject())
                .Where(upload => upload["web_template"]?["file"] is not null)
                .Select(upload => (
                    OptFile(upload["source"]!.GetValue<string>()),
                    CaptureRoot + "/" + upload["web_template"]!["file"]!.GetValue<string>(),
                    upload["sha256"]!.GetValue<string>(),
                    upload["template_id"]!.GetValue<string>())),
        ];
    }

    /// <summary>
    /// Returns every record of the upload log (accepted, variant or rejected), with the source OPT relative to the test
    /// output directory, the recorded <c>sha256</c> and <c>template_id</c>, and the <c>role</c> (<c>primary</c>,
    /// <c>variant of …</c>, <c>rejected</c>).
    /// </summary>
    public static IReadOnlyList<(string OptFile, string Sha256, string TemplateId, string Role)> UploadRecords()
    {
        var log = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CaptureRoot, "templates", "uploads.json")))!;
        return
        [
            .. log["uploads"]!.AsArray()
                .Select(upload => upload!.AsObject())
                .Select(upload => (
                    OptFile(upload["source"]!.GetValue<string>()),
                    upload["sha256"]!.GetValue<string>(),
                    upload["template_id"]!.GetValue<string>(),
                    upload["role"]!.GetValue<string>())),
        ];
    }

    /// <summary>Returns the OPT under the test output directory that an upload log <c>source</c> names.</summary>
    public static string OptFile(string source) =>
        source.StartsWith(SourcePrefix, StringComparison.Ordinal)
            ? "cnf/" + source[SourcePrefix.Length..]
            : throw new ArgumentException($"'{source}' is not a vendored CNF template.", nameof(source));

    /// <summary>Returns the lower-case hex SHA-256 of an OPT under the test output directory.</summary>
    public static string Sha256Of(string optFile) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine([AppContext.BaseDirectory, .. optFile.Split('/')]))));

    /// <summary>
    /// Returns what is wrong with pairing <paramref name="oracleCase"/> with the upload record, or <see langword="null"/>
    /// when the OPT file is the exact bytes EHRbase was sent and our generated template id is the one EHRbase reported.
    /// </summary>
    public static string? ProvenanceFailure(OracleCase oracleCase, string expectedSha256, string expectedTemplateId) =>
        ProvenanceFailure(oracleCase.Name, oracleCase.OptFile, oracleCase.TemplateId, expectedSha256, expectedTemplateId);

    /// <summary>
    /// Returns what is wrong with the OPT <paramref name="optFile"/> whose generated template id is
    /// <paramref name="templateId"/>, against an upload record, or <see langword="null"/> when both match.
    /// </summary>
    public static string? ProvenanceFailure(string name, string optFile, string templateId, string expectedSha256, string expectedTemplateId)
    {
        var actualSha256 = Sha256Of(optFile);
        var failures = new List<string>();
        if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"'{optFile}' has SHA-256 {actualSha256}, the upload log recorded {expectedSha256}");
        }

        if (!string.Equals(templateId, expectedTemplateId, StringComparison.Ordinal))
        {
            failures.Add($"generated templateId '{templateId}', the upload log recorded template_id '{expectedTemplateId}'");
        }

        return failures.Count == 0 ? null : $"{name}: {string.Join("; ", failures)}";
    }

    /// <summary>Returns the capture files present in the test output directory, relative to it, in ordinal order.</summary>
    public static IReadOnlyList<string> CaptureFiles() =>
    [
        .. Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, CaptureRoot, "templates", "web-templates"), "*.webtemplate.json", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Generates our web template for every upload with a capture and pairs it with the capture.</summary>
    public static IReadOnlyList<OracleCase> Load() => [.. Uploads().Select(upload => Load(upload.OptFile, upload.CaptureFile))];

    public static OracleCase Load(string optFile, string captureFile)
    {
        var ours = JsonNode.Parse(WebTemplateJson.Serialize(WebTemplateTrees.Generate(optFile)))!.AsObject();
        var oracle = JsonNode.Parse(OptFixtures.Text(captureFile))!.AsObject();
        var name = captureFile[(CaptureRoot + "/templates/web-templates/").Length..];
        return new OracleCase(name, optFile, OptFixtures.Load(optFile), OptFixtures.Text(optFile), ours, oracle);
    }
}
