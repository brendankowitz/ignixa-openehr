// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// The vendored openEHR CNF templates and canonical JSON compositions, copied under <c>cnf/</c> in the test output.
/// Names are '/'-separated paths relative to <c>cnf/templates</c> (for example <c>valid_templates/minimal/minimal_evaluation.opt</c>).
/// </summary>
public static class CnfFixtures
{
    public const int ValidTemplateCount = 32;

    public const int InvalidTemplateCount = 18;

    /// <summary>The one valid CNF template with children outside any C_ATTRIBUTE: the ELEMENT of an ITEM_SINGLE.</summary>
    public const string TemplateWithItemOutsideAnAttribute = "valid_templates/validation/clinical_content_validation.opt";

    // Declared before the lists below, which read it while the type initializes.
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "cnf");

    public static IReadOnlyList<string> ValidTemplates { get; } = Enumerate("valid_templates");

    public static IReadOnlyList<string> InvalidTemplates { get; } = Enumerate("invalid_templates");

    public static TheoryData<string> ValidTemplateNames => new(ValidTemplates);

    public static TheoryData<string> InvalidTemplateNames => new(InvalidTemplates);

    /// <summary>Returns the OPT XML of the template <paramref name="name"/>.</summary>
    public static string TemplateXml(string name) => File.ReadAllText(Path.Combine([Root, "templates", .. name.Split('/')]));

    /// <summary>Returns a CNF query data-load composition (<c>query/data_load/compositions/{name}.composition.json</c>).</summary>
    public static Composition QueryComposition(string name) =>
        Load(Path.Combine(Root, "query-compositions", name + ".composition.json"));

    /// <summary>Returns the canonical JSON text of the CNF query data-load composition <paramref name="name"/>.</summary>
    public static string QueryCompositionJson(string name) =>
        File.ReadAllText(Path.Combine(Root, "query-compositions", name + ".composition.json"));

    /// <summary>Returns a CNF canonical JSON composition (<c>compositions/CANONICAL_JSON/{name}.json</c>).</summary>
    public static Composition CanonicalComposition(string name) => Load(Path.Combine(Root, "compositions", name + ".json"));

    /// <summary>
    /// Returns a CNF DIRECTORY FOLDER (<c>robot/_resources/test_data_sets/directory/{name}.json</c>; <paramref name="name"/>
    /// may name a file of a sub-folder, such as <c>update/1_create_empty_directory</c>).
    /// </summary>
    public static Folder DirectoryFolder(string name) =>
        OpenEhrJson.Deserialize<Folder>(File.ReadAllBytes(Path.Combine([Root, "directory", .. (name + ".json").Split('/')])));

    /// <summary>
    /// Returns a CNF FOLDER contribution (<c>contributions/valid/minimal/{name}.json</c>) as the handler is given it: the
    /// contribution audit and, per version, its <c>data</c>, <c>preceding_version_uid</c>, <c>commit_audit</c> and
    /// <c>lifecycle_state</c>, each attribute read with <see cref="OpenEhrJson"/> at its static type, as
    /// <c>ContributionRequest</c> does, and nothing else interpreted (the server-assigned parts are absent from these fixtures).
    /// </summary>
    public static (AuditInput Audit, ContributionVersionInput[] Versions) FolderContribution(string name)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "contributions", name + ".json")));
        JsonElement root = document.RootElement;
        ContributionVersionInput[] versions =
        [
            .. root.GetProperty("versions").EnumerateArray().Select(version => new ContributionVersionInput(
                Optional<Locatable>(version, "data"),
                Optional<ObjectVersionId>(version, "preceding_version_uid"),
                Audit(version.GetProperty("commit_audit")) with { LifecycleState = Optional<DvCodedText>(version, "lifecycle_state") })),
        ];
        return (Audit(root.GetProperty("audit")), versions);
    }

    private static AuditInput Audit(JsonElement audit) =>
        new(Optional<PartyProxy>(audit, "committer"), Optional<DvText>(audit, "description"), Optional<DvCodedText>(audit, "change_type"));

    private static T? Optional<T>(JsonElement element, string name)
        where T : class =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null
            ? OpenEhrJson.Deserialize<T>(Encoding.UTF8.GetBytes(value.GetRawText()))
            : null;

    private static Composition Load(string path) => OpenEhrJson.Deserialize<Composition>(File.ReadAllBytes(path));

    private static string[] Enumerate(string directory)
    {
        string templates = Path.Combine(Root, "templates");
        return Directory.EnumerateFiles(Path.Combine(templates, directory), "*.opt", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(templates, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
