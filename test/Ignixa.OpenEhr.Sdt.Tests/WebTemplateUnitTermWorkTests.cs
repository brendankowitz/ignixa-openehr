// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// R55 C001: each unit row of a quantity is localized by looking the unit up as a term code in every language, for one
/// work unit per language. A unit is lexical text the OPT parser does not bound, so hashing it per language made the
/// cost its length times the languages. Every term code is an identifier the parser caps at 256 code units, so a longer
/// unit can match none: it is a miss without being hashed, and a unit within the cap is still looked up and found.
/// </summary>
public class WebTemplateUnitTermWorkTests
{
    private const int Languages = 16;
    private const string ValuePath = OptXml.Cluster + "/items[at0001]/value";

    private static readonly string[] OtherLanguages = [.. Enumerable.Range(1, Languages - 1).Select(index => "l" + index.ToString("D2", CultureInfo.InvariantCulture))];

    [Fact]
    public void GivenAUnitFarLongerThanAnIdentifierInSixteenLanguages_WhenItsLabelsAreLocalized_ThenItIsNeverHashedAndCostsWhatAOneCharacterUnitDoes()
    {
        const int Length = 100_000;
        (WebTemplateInputValue unit, WebTemplateGenerationContext context) = Build(new string('u', Length), termCode: null);
        WebTemplateGenerationContext oneCharacter = Build("u", termCode: null).Context;

        unit.LocalizedLabels.ShouldBeEmpty();
        context.TermCodeUnitsHashed.ShouldBe(0);
        oneCharacter.TermCodeUnitsHashed.ShouldBe(Languages);
        context.WorkUsed.ShouldBe(oneCharacter.WorkUsed);

        // The need, measured: it passes at exactly that work limit and one less is refused at the value.
        int need = context.WorkUsed;
        Build(new string('u', Length), termCode: null, new WebTemplateOptions { MaxWorkUnits = need }).Context.WorkUsed.ShouldBe(need);
        Should.Throw<WebTemplateGenerationException>(() => Build(new string('u', Length), termCode: null, new WebTemplateOptions { MaxWorkUnits = need - 1 }))
            .Issue.ShouldBe(new WebTemplateIssue(ValuePath, "work-limit", "The web template work limit was exceeded."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(256)]
    public void GivenAUnitWithinTheIdentifierCapWithATermInEveryLanguage_WhenItsLabelsAreLocalized_ThenEveryLanguagesTextIsFound(int length)
    {
        string code = new('u', length);

        (WebTemplateInputValue unit, WebTemplateGenerationContext context) = Build(code, termCode: code);

        unit.LocalizedLabels.ShouldBe([new("en", "en text"), .. OtherLanguages.Select(language => new KeyValuePair<string, string>(language, language + " text"))]);
        context.TermCodeUnitsHashed.ShouldBe(Languages * length);
    }

    [Fact]
    public void GivenAUnitOneCharacterOverTheIdentifierCap_WhenItsLabelsAreLocalized_ThenItIsAMissWithoutBeingHashed()
    {
        // Terms in every language for the longest code the parser admits; the unit is that code and one more character.
        (WebTemplateInputValue unit, WebTemplateGenerationContext context) = Build(new string('u', 257), termCode: new string('u', 256));

        unit.LocalizedLabels.ShouldBeEmpty();
        context.TermCodeUnitsHashed.ShouldBe(0);
    }

    /// <summary>Builds the inputs of a quantity whose one unit row is <paramref name="unit"/>, returning that row and the context.</summary>
    private static (WebTemplateInputValue Unit, WebTemplateGenerationContext Context) Build(string unit, string? termCode, WebTemplateOptions? options = null)
    {
        var template = OptFixtures.Parse(Template(unit, termCode));
        var context = OptFixtures.Context(template, options);
        var inputs = WebTemplateInputBuilder.Build("DV_QUANTITY", OptFixtures.Single(template, ValuePath), OptFixtures.Root(template, OptXml.Cluster), ValuePath, context);
        return (inputs.Inputs.Single(input => input.Suffix == "unit").List.Single(), context);
    }

    /// <summary>
    /// A cluster with one quantity element, whose terms are in <see cref="Languages"/> languages: <c>en</c> (the template's,
    /// the root's own terms), then <see cref="OtherLanguages"/> (component ontologies). Each language has the element's
    /// term and, when given, a term for <paramref name="termCode"/>.
    /// </summary>
    private static string Template(string unit, string? termCode)
    {
        (string Code, string Text)[] Terms(string language) =>
            termCode is null ? [("at0001", "Element")] : [("at0001", "Element"), (termCode, language + " text")];

        string quantity = $"""<children xsi:type="C_DV_QUANTITY"><rm_type_name>DV_QUANTITY</rm_type_name>{OptXml.Occurrences(1, 1)}<node_id /><list><units>{unit}</units></list></children>""";
        string item = OptXml.Complex("ELEMENT", "at0001", OptXml.Single("value", quantity, 1, 1));
        string own = string.Concat(Terms("en").Select(term => OptXml.Term(term.Code, term.Text)));
        string ontologies = string.Concat(OtherLanguages.Select(language => OptXml.Ontology(OptXml.ClusterId, language, Terms(language))));
        return OptXml.Composition(OptXml.Root("CLUSTER", OptXml.ClusterId, OptXml.Multiple("items", item), own), ontologies: ontologies);
    }
}
