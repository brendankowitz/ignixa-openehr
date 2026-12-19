// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// Generates the required example of every template in the Sdt corpus: every CNF <c>valid_templates</c> OPT, the two
/// openFHIR fixtures and every authored template. Each refusal is pinned with its code and the reason the template has no
/// required example: the two authored templates that are invalid have no web template, so they are refused at that stage,
/// before any example is generated. Each success has no RM or template validation finding against its source OPT and
/// round-trips unchanged through FLAT and STRUCTURED (write, then read) and canonical JSON and XML.
/// </summary>
public class TemplateExampleCorpusTests(ITestOutputHelper output)
{
    private static readonly string[] AuthoredTemplates =
    [
        OptFixtures.InputConstraints, OptFixtures.NoLanguageOntology, OptFixtures.GeneratorShapes, OptFixtures.InternalReferences, OptFixtures.CollapsedEvent,
    ];

    /// <summary>The authored templates that have no web template, so no example: the web template generator's refusal code and why.</summary>
    private static readonly Dictionary<string, (string Code, string Reason)> WebTemplateRefusals = new(StringComparer.Ordinal)
    {
        [OptFixtures.UnresolvedReference] = ("unresolved-reference", "An internal reference names a path no object of the template has."),
        [OptFixtures.CyclicReference] = ("depth-limit", "An internal reference reaches its own ancestor, so expanding it never ends before the depth limit."),
    };

    /// <summary>The templates that have no required example: the refusal code and why.</summary>
    private static readonly Dictionary<string, (string Code, string Reason)> Refusals = new(StringComparer.Ordinal)
    {
        ["cnf/valid_templates/removed_optional_elements/minimal_action_removed_language.opt"] =
            ("missing-required", "The template declares no language and its terms carry none, so no composition name can be derived."),
        ["cnf/valid_templates/validation/cardinality_of_section.opt"] =
            ("unsatisfiable-constraint", "The composition's content admits one member, but its sections require at least 1, 1, 3 and 3."),
        ["cnf/valid_templates/validation/clinical_content_validation.opt"] =
            ("unsupported-template", "The template has a constraint outside any attribute, which the validator reports against every composition."),
        ["openfhir/KDS_Laborbericht.opt"] =
            ("unsatisfiable-constraint", "The observation's mandatory history has one event, which requires a coded text naming a FHIR value set with no listed code; without that event the history has no member."),
    };

    [Fact]
    public void GivenTheCorpus_WhenListed_ThenItIsEveryValidCnfTemplateBothOpenFhirFixturesAndTheAuthoredTemplates()
    {
        string[] files = CorpusFiles();

        files.Length.ShouldBe(39);
        files.Count(file => file.StartsWith("cnf/", StringComparison.Ordinal)).ShouldBe(32);
        Refusals.Keys.ShouldBeSubsetOf(files);
        AuthoredFiles().ShouldBe([.. AuthoredTemplates, .. WebTemplateRefusals.Keys], ignoreOrder: true);
    }

    public static TheoryData<string> WebTemplateRefused() => [.. WebTemplateRefusals.Keys];

    [Theory]
    [MemberData(nameof(WebTemplateRefused))]
    public void GivenAnAuthoredTemplateWithoutAWebTemplate_WhenItsExampleIsSought_ThenTheWebTemplateStageRefusesItWithItsPinnedCode(string file)
    {
        OperationalTemplate source = OptFixtures.Load(file);

        WebTemplateGenerationException refusal = Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(source));

        refusal.Issue.Code.ShouldBe(WebTemplateRefusals[file].Code);
        output.WriteLine($"{file}: web template refused {refusal.Issue.Code}");
    }

    [Fact]
    public void GivenTheCorpus_WhenEveryExampleIsGenerated_ThenThirtyFiveSucceedAndFourArePinnedRefusals()
    {
        var outcomes = CorpusFiles().Select(file => (File: file, Result: ExampleHarness.Generate(Template(file)))).ToList();

        string[] refused = [.. outcomes.Where(outcome => !outcome.Result.IsSuccess).Select(outcome => outcome.File)];
        output.WriteLine($"examples: {outcomes.Count - refused.Length} generated, {refused.Length} refused");
        refused.ShouldBe(Refusals.Keys.Order(StringComparer.Ordinal), ignoreOrder: true);
        (outcomes.Count - refused.Length).ShouldBe(35);
    }

    public static TheoryData<string> Corpus() => [.. CorpusFiles()];

    /// <summary>Every authored template of the test data.</summary>
    private static string[] AuthoredFiles() =>
        [
            .. Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "TestData"), "*.opt")
                .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/')),
        ];

    private static string[] CorpusFiles()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "cnf", "valid_templates");
        return
        [
            .. Directory.EnumerateFiles(root, "*.opt", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
            OptFixtures.BloodPressure,
            OptFixtures.KdsLaborbericht,
            .. AuthoredTemplates,
        ];
    }

    [Theory]
    [MemberData(nameof(Corpus))]
    public void GivenCorpusTemplate_WhenExampleGenerated_ThenItIsValidAndRoundTripsOrIsAPinnedRefusal(string file)
    {
        OperationalTemplate source = OptFixtures.Load(file);
        WebTemplate template = Template(file);

        SdtReadResult result = ExampleHarness.Generate(template);

        if (!result.IsSuccess)
        {
            output.WriteLine($"{file}: refused {result.Issues[0].Code} at {result.Issues[0].Path}");
            Refusals.ShouldContainKey(file, $"Unpinned refusal {result.Issues[0].Code} at {result.Issues[0].Path}");
            result.Issues[0].Code.ShouldBe(Refusals[file].Code);
            return;
        }

        Refusals.ShouldNotContainKey(file);
        Rm.Composition example = result.Composition;
        result.Issues.ShouldBeEmpty();
        example.Uid.ShouldBeNull();
        string canonical = Canonical(example);
        output.WriteLine($"{file}: {canonical}");
        RmValidator.Validate(example).Select(issue => $"{issue.Path}: {issue.Rule}").ShouldBeEmpty();
        TemplateValidator.Validate(example, source).Select(issue => $"{issue.Path}: {issue.Code}").ShouldBeEmpty();

        SdtFormatOptions options = ExampleHarness.Options();
        Canonical(Flat.Read(Flat.Write(example, template, options), template, options).Accepted()).ShouldBe(canonical);
        Canonical(Structured.Read(Structured.Write(example, template, options), template, options).Accepted()).ShouldBe(canonical);
        Canonical(OpenEhrJson.Deserialize(OpenEhrJson.Serialize(example), "COMPOSITION")).ShouldBe(canonical);
        Canonical(OpenEhrXml.Deserialize(OpenEhrXml.Serialize(example), "COMPOSITION")).ShouldBe(canonical);
    }
}
