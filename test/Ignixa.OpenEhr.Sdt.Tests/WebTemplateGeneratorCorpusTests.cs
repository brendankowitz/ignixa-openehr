// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Every valid CNF template, the openFHIR fixtures and the authored templates that generate (escaped name predicates,
/// internal reference use sites, a collapsed event) produce a well-formed web template with default options.
/// </summary>
public class WebTemplateGeneratorCorpusTests(ITestOutputHelper output)
{
    /// <summary>The authored templates that generate; the unresolved and cyclic reference templates are refused by design.</summary>
    private static readonly string[] AuthoredTemplates =
    [
        OptFixtures.InputConstraints, OptFixtures.NoLanguageOntology, OptFixtures.GeneratorShapes, OptFixtures.InternalReferences, OptFixtures.CollapsedEvent,
    ];

    public static TheoryData<string> CorpusTemplates() => [.. CorpusFiles()];

    private static string[] CorpusFiles()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "cnf", "valid_templates");
        var files = Directory.EnumerateFiles(root, "*.opt", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .Append(OptFixtures.BloodPressure)
            .Append(OptFixtures.KdsLaborbericht)
            .Concat(AuthoredTemplates);
        return [.. files];
    }

    [Fact]
    public void GivenTestOutput_WhenCorpusListed_ThenAllValidCnfTemplatesAndBothOpenFhirFixturesAreThere()
    {
        var templates = CorpusFiles();

        templates.Count(file => file.StartsWith("cnf/", StringComparison.Ordinal)).ShouldBe(32);
        templates.ShouldContain(OptFixtures.BloodPressure);
        templates.ShouldContain(OptFixtures.KdsLaborbericht);
        templates.Where(file => file.StartsWith("TestData/", StringComparison.Ordinal)).ShouldBe(AuthoredTemplates);
    }

    [Theory]
    [MemberData(nameof(CorpusTemplates))]
    public void GivenCorpusTemplate_WhenGeneratedWithDefaults_ThenIdsAreUniqueAmongSiblingsAndEveryPathParses(string file)
    {
        var template = WebTemplateTrees.Generate(file);

        WebTemplateJson.Serialize(template).ShouldNotBeNullOrEmpty();
        template.Tree.RmType.ShouldBe("COMPOSITION");
        template.Tree.AqlPath.ShouldBe(string.Empty);
        foreach (var node in template.Tree.SelfAndDescendants())
        {
            node.ChildIds().ShouldBeUnique($"children of '{node.AqlPath}'");
            if (node != template.Tree)
            {
                node.AqlPath.Length.ShouldBeLessThanOrEqualTo(ArchetypePath.MaxLength);
                var parsed = ArchetypePath.Parse(node.AqlPath);
                parsed.IsSuccess.ShouldBeTrue($"'{node.AqlPath}': {string.Join("; ", parsed.Issues.Select(issue => issue.Message))}");
            }
        }

        var counts = template.Issues.GroupBy(issue => issue.Code).Select(group => $"{group.Key}: {group.Count()}");
        output.WriteLine($"{file} -> {string.Join(", ", counts.DefaultIfEmpty("none"))}");
    }
}
