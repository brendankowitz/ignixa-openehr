// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateGenerationContextTests
{
    private const string ClusterRoot = "/content[openEHR-EHR-CLUSTER.sdt_inputs.v1]";
    private const string ActionRoot = "/content[openEHR-EHR-ACTION.minimal.v1]";

    [Fact]
    public void GivenTemplateWithLanguage_WhenContextCreated_ThenItIsTheDefaultLanguageWithoutWarning()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure), new WebTemplateOptions { DefaultLanguage = "de" });

        context.DefaultLanguage.ShouldBe("en");
        context.Languages.ShouldBe(["en"]);
        context.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOntologyLanguages_WhenContextCreated_ThenLanguagesAreDefaultFirstThenOthersInOrdinalOrder()
    {
        OptFixtures.Context(OptFixtures.Load(OptFixtures.KdsLaborbericht)).Languages.ShouldBe(["en", "de", "nb"]);

        // The component ontology declares de before ar.
        OptFixtures.Context(OptFixtures.Load(OptFixtures.InputConstraints)).Languages.ShouldBe(["en", "ar", "de"]);
    }

    [Fact]
    public void GivenNoTemplateLanguage_WhenContextCreated_ThenEnglishIsAssumedWithWarning()
    {
        var template = OptFixtures.Load(OptFixtures.RemovedLanguage);
        var context = OptFixtures.Context(template);

        context.DefaultLanguage.ShouldBe("en");
        context.Languages.ShouldBe(["en"]);
        context.Diagnostics.Issues.ShouldBe([new WebTemplateIssue("/", "no-template-language", "The template declares no language; a default language was assumed.")]);
        context.FindTerm(OptFixtures.Root(template, ActionRoot), "at0003", "en", "/").ShouldNotBeNull().Text.ShouldBe("Planned");
    }

    [Fact]
    public void GivenNoTemplateLanguageAndOptionLanguage_WhenContextCreated_ThenEmbeddedTermsAreInTheOptionLanguage()
    {
        var template = OptFixtures.Load(OptFixtures.RemovedLanguage);
        var context = OptFixtures.Context(template, new WebTemplateOptions { DefaultLanguage = "es" });

        context.DefaultLanguage.ShouldBe("es");
        context.Languages.ShouldBe(["es"]);
        context.Diagnostics.Issues.Single().Code.ShouldBe("no-template-language");
        context.FindTerm(OptFixtures.Root(template, ActionRoot), "at0003", "es", "/").ShouldNotBeNull().Text.ShouldBe("Planned");
        context.FindTerm(OptFixtures.Root(template, ActionRoot), "at0003", "en", "/").ShouldBeNull();
    }

    [Fact]
    public void GivenNoTemplateLanguageButOntologyLanguages_WhenContextCreated_ThenTheOrdinallyFirstOneIsUsed()
    {
        var template = OptFixtures.Load(OptFixtures.NoLanguageOntology);
        var context = OptFixtures.Context(template);

        context.DefaultLanguage.ShouldBe("de");
        context.Languages.ShouldBe(["de", "nb"]);
        context.FindTerm(template.Definition, "at0000", "de", "/").ShouldNotBeNull().Text.ShouldBe("Embedded");
        context.FindTerm(template.Definition, "at0000", "nb", "/").ShouldNotBeNull().Text.ShouldBe("Norsk");
    }

    [Fact]
    public void GivenOwnerAndLanguage_WhenTermLookedUp_ThenOnlyTheOwnersTermsInThatLanguageAreUsed()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var context = OptFixtures.Context(template);
        var cluster = OptFixtures.Root(template, ClusterRoot);

        context.FindTerm(cluster, "at0010", "en", "/").ShouldNotBeNull().Text.ShouldBe("Red");
        context.FindTerm(cluster, "at0010", "de", "/").ShouldNotBeNull().Text.ShouldBe("Rot");
        context.FindTerm(cluster, "at0010", "fr", "/").ShouldBeNull();
        context.FindTerm(cluster, "at0099", "en", "/").ShouldBeNull();

        // The component ontology belongs to the cluster, not to the composition that contains it.
        context.FindTerm(template.Definition, "at0010", "de", "/").ShouldBeNull();
    }

    [Fact]
    public void GivenCodeWithTerms_WhenLocalized_ThenMapsFollowTheLanguageOrderAndSkipMissingLanguages()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var term = OptFixtures.Context(template).Localize(OptFixtures.Root(template, ClusterRoot), "at0010", "/");

        term.Text.ShouldBe("Red");
        term.Texts.ToArray().ShouldBe([new("en", "Red"), new("ar", "أحمر"), new("de", "Rot")]);
        term.Descriptions.ToArray().ShouldBe([new("en", "The colour red."), new("de", "Die Farbe Rot.")]);
    }

    [Fact]
    public void GivenCodeWithoutDefaultLanguageTerm_WhenLocalized_ThenTextIsNull()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var term = OptFixtures.Context(template).Localize(OptFixtures.Root(template, ClusterRoot), "at0012", "/");

        term.Text.ShouldBeNull();
        term.Texts.ShouldBeEmpty();
        term.Descriptions.ShouldBeEmpty();
    }

    [Fact]
    public void GivenNodeLimit_WhenChargedToExactlyTheLimit_ThenOneMoreIsRefused()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure), new WebTemplateOptions { MaxNodes = 3 });
        context.ChargeNodes(2, "/a");
        context.ChargeNodes(1, "/a");

        var refusal = Should.Throw<WebTemplateGenerationException>(() => context.ChargeNodes(1, "/a/b"));

        refusal.Issue.ShouldBe(new WebTemplateIssue("/a/b", "node-limit", "The web template node limit was exceeded."));
    }

    [Fact]
    public void GivenWorkLimit_WhenTermLookupsReachIt_ThenTheNextLookupIsRefusedBeforeItRuns()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var context = OptFixtures.Context(template, new WebTemplateOptions { MaxWorkUnits = 2 });
        var cluster = OptFixtures.Root(template, ClusterRoot);
        context.FindTerm(cluster, "at0010", "en", "/x");
        context.ChargeWork(1, "/x");

        var refusal = Should.Throw<WebTemplateGenerationException>(() => context.FindTerm(cluster, "at0010", "de", "/x/y"));

        refusal.Issue.ShouldBe(new WebTemplateIssue("/x/y", "work-limit", "The web template work limit was exceeded."));
    }

    [Fact]
    public void GivenTextLimit_WhenChargedToExactlyTheLimit_ThenOneMoreCharacterIsRefused()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure), new WebTemplateOptions { MaxTextCharacters = 5 });
        context.ChargeText("abc", string.Empty).ShouldBe("abc");
        context.ChargeText("de", string.Empty);

        var refusal = Should.Throw<WebTemplateGenerationException>(() => context.ChargeText("f", string.Empty));

        refusal.Issue.ShouldBe(new WebTemplateIssue("/", "text-limit", "The web template text limit was exceeded."));
    }

    [Fact]
    public void GivenRootPath_WhenWarned_ThenTheIssueIsAtSlash()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure));

        context.Warn(string.Empty, "missing-term", "m");

        context.Diagnostics.Issues.ShouldBe([new WebTemplateIssue("/", "missing-term", "m")]);
    }

    [Fact]
    public void GivenRubricPort_WhenRubricRequested_ThenItIsChargedAsATermLookup()
    {
        var context = OptFixtures.Context(
            OptFixtures.Load(OptFixtures.BloodPressure),
            new WebTemplateOptions { OpenEhrTermRubrics = new FakeRubrics(("433", "en", "event")), MaxWorkUnits = 1 });

        context.Rubric("433", "en", "/category").ShouldBe("event");
        Should.Throw<WebTemplateGenerationException>(() => context.Rubric("433", "en", "/category")).Issue.Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenNoRubricPort_WhenRubricRequested_ThenNoneIsReturnedAndNothingIsCharged()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure), new WebTemplateOptions { MaxWorkUnits = 1 });

        context.Rubric("433", "en", "/category").ShouldBeNull();
        context.Rubric("433", "en", "/category").ShouldBeNull();
    }
}
