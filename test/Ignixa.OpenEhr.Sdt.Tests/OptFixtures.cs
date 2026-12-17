// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Loads the vendored and authored templates and locates value constraints in them.</summary>
internal static class OptFixtures
{
    public const string BloodPressure = "openfhir/Blood Pressure.opt";
    public const string KdsLaborbericht = "openfhir/KDS_Laborbericht.opt";
    public const string AllTypes = "cnf/valid_templates/all_types/Test_all_types.opt";
    public const string VitalSigns = "cnf/valid_templates/all_types/ehrn_vital_signs.v2.opt";
    public const string MinimalAction = "cnf/valid_templates/minimal/minimal_action.opt";
    public const string MinimalAction2 = "cnf/valid_templates/minimal/minimal_action_2.opt";
    public const string ProportionIsIntegral = "cnf/valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt";
    public const string MinimalAdmin = "cnf/valid_templates/minimal/minimal_admin.opt";
    public const string ObservationInstruction = "cnf/valid_templates/minimal_entry_combination/obs_inst.opt";
    public const string RemovedLanguage = "cnf/valid_templates/removed_optional_elements/minimal_action_removed_language.opt";
    public const string InputConstraints = "TestData/input_constraints.opt";
    public const string NoLanguageOntology = "TestData/no_language_ontology.opt";

    private static readonly ConcurrentDictionary<string, OperationalTemplate> Cache = new(StringComparer.Ordinal);

    /// <summary>Parses the template at <paramref name="relativePath"/> under the test output directory (cached; templates are immutable).</summary>
    public static OperationalTemplate Load(string relativePath) =>
        Cache.GetOrAdd(relativePath, static path =>
        {
            using var stream = File.OpenRead(Path.Combine([AppContext.BaseDirectory, .. path.Split('/')]));
            return OperationalTemplateParser.Parse(stream);
        });

    /// <summary>Returns the archetype root at <paramref name="rootPath"/>.</summary>
    public static CArchetypeRoot Root(OperationalTemplate template, string rootPath) =>
        rootPath == "/" ? template.Definition : template.FindByPath(rootPath).OfType<CArchetypeRoot>().Single();

    /// <summary>Returns the single constraint object at <paramref name="path"/>.</summary>
    public static CObject Single(OperationalTemplate template, string path) => template.FindByPath(path).Single();

    public static WebTemplateGenerationContext Context(OperationalTemplate template, WebTemplateOptions? options = null) =>
        new(template, options ?? new WebTemplateOptions());

    /// <summary>Serializes <paramref name="inputs"/> the way a web template writes them, as compact JSON.</summary>
    public static string Json(IReadOnlyList<WebTemplateInput> inputs)
    {
        var node = new WebTemplateNode("n", "ELEMENT", string.Empty, 0, 1) { Inputs = inputs };
        using var document = JsonDocument.Parse(WebTemplateJson.Serialize(new WebTemplate("t", "en", ["en"], node)));
        return document.RootElement.GetProperty("tree").TryGetProperty("inputs", out var written) ? written.GetRawText() : "[]";
    }
}
