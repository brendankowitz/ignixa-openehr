// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    /// <summary>Returns the (source OPT, capture file) pairs of the upload log, both relative to the test output directory.</summary>
    public static IReadOnlyList<(string OptFile, string CaptureFile)> Uploads()
    {
        var log = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, CaptureRoot, "templates", "uploads.json")))!;
        return
        [
            .. log["uploads"]!.AsArray()
                .Select(upload => upload!.AsObject())
                .Where(upload => upload["web_template"]?["file"] is not null)
                .Select(upload => (
                    "cnf/" + upload["source"]!.GetValue<string>()[SourcePrefix.Length..],
                    CaptureRoot + "/" + upload["web_template"]!["file"]!.GetValue<string>())),
        ];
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
