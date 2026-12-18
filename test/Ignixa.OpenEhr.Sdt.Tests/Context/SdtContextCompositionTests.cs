// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using static Ignixa.OpenEhr.Sdt.Tests.Context.ContextHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>Composition-level context: language, territory, composer, category, the event context and links.</summary>
public class SdtContextCompositionTests
{
    public const string En = """{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"},"code_string":"en"}""";
    public const string Us = """{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_3166-1"},"code_string":"US"}""";
    public const string Event = """{"_type":"DV_CODED_TEXT","value":"event","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"433"}}""";
    public const string OtherCare = """{"_type":"DV_CODED_TEXT","value":"other care","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"238"}}""";
    public const string Silvia = """{"_type":"PARTY_IDENTIFIED","name":"Silvia Blake"}""";
    public const string Time = "2021-04-01T12:40:31.418954+02:00";
    public const string ActionField = "\"minimal_action.en.v1/minimal:0/ism_transition/current_state|code\": \"532\"";

    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\"";

    private static WebTemplate Action => ContextTemplates.Action;

    public static string DateTime(string value) => $$"""{"_type":"DV_DATE_TIME","value":"{{value}}"}""";

    [Fact]
    public void GivenGeneralContext_WhenResolved_ThenEveryCompositionAndEntryDefaultHasItsSource()
    {
        ContextOutcome outcome = Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", {{ActionField}} }""");

        outcome.Accepted().ShouldBe(
        [
            "/ category Template " + Event,
            "/ language Context " + En,
            "/ territory Context " + Us,
            "/ composer Context " + Silvia,
            "/ context/start_time Context " + DateTime(Time),
            "/ context/setting Default " + OtherCare,
            "/content[0] language Context " + En,
            """/content[0] encoding Default {"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"},"code_string":"UTF-8"}""",
            """/content[0] subject Default {"_type":"PARTY_SELF"}""",
            "/content[0] time Context " + DateTime(Time),
        ]);
        outcome.Warnings.ShouldBeEmpty();
        outcome.Clock.Reads.ShouldBe(0);
        outcome.Plan!.Language.ShouldBe("en");
    }

    [Fact]
    public void GivenNoContextTime_WhenResolved_ThenOneClockSnapshotFeedsEveryDerivedTimeWithCoalescedWarnings()
    {
        ContextOutcome outcome = Resolve(Action, $$"""{ {{Base}}, {{ActionField}} }""");

        outcome.Accepted().Where(line => line.Contains("time", StringComparison.Ordinal)).ShouldBe(
        [
            "/ context/start_time Clock " + DateTime(NowText),
            "/content[0] time Clock " + DateTime(NowText),
        ]);
        outcome.Warnings.ShouldBe(["defaulted-time /context/start_time -", "defaulted-time /content[0]/time -"]);
        outcome.Clock.Reads.ShouldBe(1);
    }

    [Fact]
    public void GivenTwoActionsWithoutTime_WhenResolved_ThenTheWarningIsCoalescedPerTargetClass()
    {
        ContextOutcome outcome = Resolve(Action, $$"""{ {{Base}}, {{ActionField}}, "minimal_action.en.v1/minimal:1/ism_transition/current_state|code": "532" }""");

        outcome.Warnings.ShouldBe(["defaulted-time /context/start_time -", "defaulted-time /content[0]/time -"]);
        outcome.Clock.Reads.ShouldBe(1);
    }

    [Theory]
    [InlineData("\"ctx/territory\": \"US\", \"ctx/composer_name\": \"A\"", "/language")]
    [InlineData("\"ctx/language\": \"en\", \"ctx/composer_name\": \"A\"", "/territory")]
    [InlineData("\"ctx/language\": \"en\", \"ctx/territory\": \"US\"", "/composer")]
    [InlineData("\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_self\": false", "/composer")]
    public void GivenARequiredCompositionAttributeWithoutValueOrContext_WhenResolved_ThenMissingRequired(string context, string path) =>
        Resolve(Action, $$"""{ {{context}}, {{ActionField}} }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", path));

    [Fact]
    public void GivenExplicitLanguageAndContextLanguage_WhenResolved_ThenTheExplicitWinsWithAWarningAndEntriesStillTakeContext()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { "ctx/language": "de", "ctx/territory": "US", "ctx/composer_name": "Silvia Blake", "ctx/time": "{{Time}}", "minimal_action.en.v1/language|code": "en", "minimal_action.en.v1/language|terminology": "ISO_639-1", {{ActionField}} }
            """);

        outcome.Accepted().ShouldNotContain(line => line.StartsWith("/ language", StringComparison.Ordinal));
        outcome.Accepted().ShouldContain("""/content[0] language Context {"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"},"code_string":"de"}""");
        outcome.Warnings.ShouldBe(["context-overridden /language 0"]);
        outcome.Plan!.Language.ShouldBe("en");
    }

    [Fact]
    public void GivenExplicitLanguageOnly_WhenResolved_ThenEntriesTakeTheCompositionsLanguage() =>
        Resolve(Action, $$"""
            { "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "{{Time}}", "minimal_action.en.v1/language|code": "en", "minimal_action.en.v1/language|terminology": "ISO_639-1", {{ActionField}} }
            """).Accepted().ShouldContain("/content[0] language Derived " + En);

    [Fact]
    public void GivenCompositionLanguageWithoutALabelForTheTemplateCategory_WhenResolved_ThenUnresolvedTermNotAnotherLanguagesLabel() =>
        Resolve(Action, $$"""{ "ctx/language": "de", "ctx/territory": "US", "ctx/composer_name": "A", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", "/category"));

    [Fact]
    public void GivenComposerSelfWithAnId_WhenResolved_ThenASelfComposerWithTheContextReference()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { "ctx/language": "en", "ctx/territory": "US", "ctx/composer_self": true, "ctx/composer_id": "123", "ctx/id_namespace": "HOSPITAL-NS", "ctx/id_scheme": "HS", "ctx/time": "{{Time}}", {{ActionField}} }
            """);

        outcome.Accepted().ShouldContain("""/ composer Context {"_type":"PARTY_SELF","external_ref":{"_type":"PARTY_REF","namespace":"HOSPITAL-NS","type":"PERSON","id":{"_type":"GENERIC_ID","value":"123","scheme":"HS"}}}""");
        outcome.Warnings.ShouldBe(["assumed-reference / 3"]);
        (outcome.Plan!.References.Namespace, outcome.Plan.References.Scheme).ShouldBe(("HOSPITAL-NS", "HS"));
        outcome.Plan.UnusedReferenceWarnings().ShouldBeEmpty();
    }

    [Fact]
    public void GivenComposerNameAndId_WhenResolved_ThenAnIdentifiedComposerWithAHierarchicalIdWithoutScheme() =>
        Resolve(Action, $$"""
            { {{Base}}, "ctx/composer_id": "123", "ctx/id_namespace": "N", "ctx/time": "{{Time}}", {{ActionField}} }
            """).Accepted().ShouldContain("""/ composer Context {"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"N","type":"PERSON","id":{"_type":"HIER_OBJECT_ID","value":"123"}},"name":"Silvia Blake"}""");

    [Fact]
    public void GivenComposerIdWithoutNamespace_WhenResolved_ThenMissingRequiredAtTheContextField() =>
        Resolve(Action, $$"""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_id": "123", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", ordinal: 2));

    [Fact]
    public void GivenComposerSelfAndName_WhenResolved_ThenConflict() =>
        Resolve(Action, $$"""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/composer_self": true, {{ActionField}} }""").Refused()
            .ShouldBe(Issue("conflict", "Conflicting field assignments.", ordinal: 3));

    [Fact]
    public void GivenComposerSelfAndAnExplicitComposerReference_WhenResolved_ThenTheExplicitComposerIsReadAsSelf()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { "ctx/language": "en", "ctx/territory": "US", "ctx/composer_self": true, "ctx/time": "{{Time}}", "minimal_action.en.v1/composer|id": "1", "minimal_action.en.v1/composer|id_namespace": "N", {{ActionField}} }
            """);

        outcome.Accepted().ShouldNotContain(line => line.StartsWith("/ composer", StringComparison.Ordinal));
        outcome.Plan!.ComposerSelf.ShouldBeTrue();
        outcome.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExplicitComposerAndContextComposer_WhenResolved_ThenTheContextIsOverridden()
    {
        ContextOutcome outcome = Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "minimal_action.en.v1/composer|name": "B", {{ActionField}} }""");

        outcome.Accepted().ShouldNotContain(line => line.StartsWith("/ composer", StringComparison.Ordinal));
        outcome.Warnings.ShouldBe(["context-overridden /composer 2"]);
        outcome.Plan!.ComposerSelf.ShouldBeFalse();
    }

    [Theory]
    [InlineData("\"ctx/composer_self\": \"true\"", 3)]
    [InlineData("\"ctx/time\": \"yesterday\"", 3)]
    [InlineData("\"ctx/location\": 1", 3)]
    public void GivenContextValueOfTheWrongKind_WhenResolved_ThenInvalidValueAtItsOrdinal(string field, int ordinal) =>
        Resolve(Action, $$"""{ {{Base}}, {{field}}, {{ActionField}} }""").Refused().ShouldBe(Issue("invalid-value", "Invalid field value.", ordinal: ordinal));

    [Fact]
    public void GivenSuffixOnASimpleContextField_WhenResolved_ThenUnknownSuffix() =>
        Resolve(Action, $$"""{ "ctx/language|code": "en", "ctx/territory": "US", "ctx/composer_name": "A", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("unknown-suffix", "Unknown attribute suffix.", ordinal: 0, kind: SdtIssueKind.Suffix, span: (13, 4)));

    [Fact]
    public void GivenTemplateCategoryWithoutALabel_WhenResolved_ThenUnresolvedTermNotAnInventedDisplay() =>
        Resolve(ContextTemplates.Unlabelled, $$"""{ {{Base}}, "obs_inst.en.v1/minimal:0/text": "t" }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", "/category"));

    [Fact]
    public void GivenExplicitCategory_WhenResolved_ThenNoCategoryDefault() =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "minimal_action.en.v1/category|code": "433", {{ActionField}} }""")
            .Accepted().ShouldNotContain(line => line.StartsWith("/ category", StringComparison.Ordinal));

    [Theory]
    [InlineData("238")]
    [InlineData("other care")]
    public void GivenContextSettingAsCodeOrDisplayOfTheStatedDefault_WhenResolved_ThenOtherCare(string setting) =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/setting": "{{setting}}", {{ActionField}} }""").Accepted()
            .ShouldContain("/ context/setting Context " + OtherCare);

    [Fact]
    public void GivenContextSettingWithATermRow_WhenResolved_ThenTheRowGivesTheCode() =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/setting": "home", {{ActionField}} }""", new SdtFormatOptions { TerminologyRows = [new("setting", "en", "225", "home")] })
            .Accepted().ShouldContain("""/ context/setting Context {"_type":"DV_CODED_TEXT","value":"home","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"225"}}""");

    [Fact]
    public void GivenContextSettingNoTermResolves_WhenResolved_ThenUnresolvedTerm() =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/setting": "home", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", ordinal: 4));

    [Fact]
    public void GivenEndTimeLocationAndFacility_WhenResolved_ThenTheyDefaultTheEventContext()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "ctx/end_time": "2021-05-01T12:40:31Z", "ctx/location": "Lab B2", "ctx/health_care_facility|name": "Hospital", "ctx/health_care_facility|id": "9091", "ctx/id_namespace": "HOSPITAL-NS", {{ActionField}} }
            """);

        outcome.Accepted().Where(line => line.StartsWith("/ context", StringComparison.Ordinal)).ShouldBe(
        [
            "/ context/start_time Context " + DateTime(Time),
            "/ context/setting Default " + OtherCare,
            "/ context/end_time Context " + DateTime("2021-05-01T12:40:31Z"),
            "/ context/location Context \"Lab B2\"",
            """/ context/health_care_facility Context {"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"HOSPITAL-NS","type":"ORGANISATION","id":{"_type":"HIER_OBJECT_ID","value":"9091"}},"name":"Hospital"}""",
        ]);
        outcome.Warnings.ShouldBe(["assumed-reference / 7"]);
    }

    [Fact]
    public void GivenAnExplicitContextField_WhenResolved_ThenTheStagedContextTakesTheDefaultsAndTheShadowedFamilyIsOverridden()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "ctx/location": "Lab B2", "minimal_action.en.v1/context/_location": "Ward 3", {{ActionField}} }
            """);

        outcome.Accepted().Where(line => line.StartsWith("/context", StringComparison.Ordinal)).ShouldBe(
        [
            "/context start_time Context " + DateTime(Time),
            "/context setting Default " + OtherCare,
        ]);
        outcome.Warnings.ShouldBe(["context-overridden /context/location 4"]);
    }

    [Fact]
    public void GivenARawContext_WhenResolved_ThenItTakesNoDefault() =>
        Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "minimal_action.en.v1/context|raw": { "_type": "EVENT_CONTEXT", "start_time": { "_type": "DV_DATE_TIME", "value": "2021-01-01T00:00:00Z" } }, {{ActionField}} }
            """).Accepted().ShouldNotContain(line => line.StartsWith("/ context", StringComparison.Ordinal) || line.StartsWith("/context", StringComparison.Ordinal));

    [Fact]
    public void GivenParticipationFamilies_WhenResolved_ThenEachIndexIsOneParticipationDefaultedOnContextAndEveryEntry()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            {
              {{Base}},
              "ctx/time": "{{Time}}",
              "ctx/participation_name:0": "Dr. Marcus Johnson",
              "ctx/participation_function:0": "requester",
              "ctx/participation_mode:0": "not specified",
              "ctx/participation_id:0": "199",
              "ctx/participation_identifiers:0": "issuer1::assigner1::id1::PERSON;::::id2::",
              "ctx/participation_function:1": "performer",
              "ctx/participation_name:1": "Lara Markham",
              "ctx/participation_identifiers:1|id:0": "id3",
              "ctx/participation_identifiers:1|type:0": "PERSON",
              "ctx/id_namespace": "HOSPITAL-NS",
              {{ActionField}}
            }
            """, new SdtFormatOptions { TerminologyRows = [Objects.ObjectHarness.NotSpecified] });

        const string Participations = """[{"_type":"PARTICIPATION","function":{"_type":"DV_TEXT","value":"requester"},"mode":{"_type":"DV_CODED_TEXT","value":"not specified","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"193"}},"performer":{"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"HOSPITAL-NS","type":"PERSON","id":{"_type":"HIER_OBJECT_ID","value":"199"}},"name":"Dr. Marcus Johnson","identifiers":[{"_type":"DV_IDENTIFIER","issuer":"issuer1","assigner":"assigner1","id":"id1","type":"PERSON"},{"_type":"DV_IDENTIFIER","id":"id2"}]}},{"_type":"PARTICIPATION","function":{"_type":"DV_TEXT","value":"performer"},"performer":{"_type":"PARTY_IDENTIFIED","name":"Lara Markham","identifiers":[{"_type":"DV_IDENTIFIER","id":"id3","type":"PERSON"}]}}]""";
        outcome.Accepted().ShouldContain("/ context/participations Context " + Participations);
        outcome.Accepted().ShouldContain("/content[0] other_participations Context " + Participations);
        outcome.Warnings.ShouldBe(["assumed-reference / 7"]);
    }

    [Fact]
    public void GivenExplicitContextParticipation_WhenResolved_ThenOnlyEntriesTakeTheContextParticipations()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "ctx/participation_function:0": "f", "ctx/participation_name:0": "A", "minimal_action.en.v1/context/_participation:0|function": "g", "minimal_action.en.v1/context/_participation:0|name": "B", {{ActionField}} }
            """);

        outcome.Accepted().ShouldNotContain(line => line.Contains("participations", StringComparison.Ordinal) && line.StartsWith("/context", StringComparison.Ordinal));
        outcome.Accepted().ShouldContain(line => line.StartsWith("/content[0] other_participations Context", StringComparison.Ordinal));
        outcome.Warnings.ShouldBe(["context-overridden /context/participations 4"]);
    }

    [Fact]
    public void GivenCompactAndSuffixedIdentifiersForOneParticipation_WhenResolved_ThenConflict() =>
        Resolve(Action, $$"""
            { {{Base}}, "ctx/participation_function:0": "f", "ctx/participation_name:0": "A", "ctx/participation_identifiers:0": "::::x::", "ctx/participation_identifiers:0|id:0": "y", {{ActionField}} }
            """).Refused().ShouldBe(Issue("conflict", "Conflicting field assignments.", ordinal: 6));

    [Theory]
    [InlineData("\"ctx/participation_name:0\": \"A\"", 3)]
    [InlineData("\"ctx/participation_function:0\": \"f\"", 3)]
    [InlineData("\"ctx/participation_function:0\": \"f\", \"ctx/participation_identifiers:0|type:0\": \"T\"", 4)]
    public void GivenParticipationWithoutFunctionOrPerformerOrIdentifierId_WhenResolved_ThenMissingRequired(string fields, int ordinal) =>
        Resolve(Action, $$"""{ {{Base}}, {{fields}}, {{ActionField}} }""").Refused().ShouldBe(Issue("missing-required", "Required field missing.", ordinal: ordinal));

    [Fact]
    public void GivenMalformedCompactIdentifiers_WhenResolved_ThenTheParserIssueAtTheContextField() =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/participation_function:0": "f", "ctx/participation_identifiers:0": "a::b", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("invalid-value", "Invalid field value.", ordinal: 4, kind: SdtIssueKind.Identifier, span: (4, 0)));

    [Fact]
    public void GivenParticipationModeWithoutATermRow_WhenResolved_ThenUnresolvedTerm() =>
        Resolve(Action, $$"""{ {{Base}}, "ctx/participation_function:0": "f", "ctx/participation_name:0": "A", "ctx/participation_mode:0": "not specified", {{ActionField}} }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", ordinal: 5));

    [Fact]
    public void GivenContextLinks_WhenResolved_ThenEveryStagedLocatableWithoutLinksTakesThemAndCreatedOnesToo()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "ctx/link:0|type": "problem", "ctx/link:0|meaning": "related", "ctx/link:0|target": "ehr://p", {{ActionField}} }
            """);

        const string Links = """[{"_type":"LINK","meaning":{"_type":"DV_TEXT","value":"related"},"type":{"_type":"DV_TEXT","value":"problem"},"target":{"_type":"DV_EHR_URI","value":"ehr://p"}}]""";
        outcome.Accepted().Where(line => line.Contains(" links ", StringComparison.Ordinal)).ShouldBe(["/ links Context " + Links, "/content[0] links Context " + Links]);
        outcome.Plan!.CreatedLocatableDefaults.Select(value => string.Join('/', value.Path) + " " + Json(value.Create(new Formats.Fields.SdtLedger(new SdtFormatOptions())))).ShouldBe(["links " + Links]);
    }

    [Fact]
    public void GivenExplicitLinkOnTheComposition_WhenResolved_ThenOnlyItIsNotDefaulted()
    {
        ContextOutcome outcome = Resolve(Action, $$"""
            { {{Base}}, "ctx/time": "{{Time}}", "ctx/link:0|type": "problem", "ctx/link:0|meaning": "related", "ctx/link:0|target": "ehr://p", "minimal_action.en.v1/_link:0|type": "t", "minimal_action.en.v1/_link:0|meaning": "m", "minimal_action.en.v1/_link:0|target": "ehr://q", {{ActionField}} }
            """);

        outcome.Accepted().Where(line => line.Contains(" links ", StringComparison.Ordinal)).Select(line => line[..line.IndexOf(" Context", StringComparison.Ordinal)]).ShouldBe(["/content[0] links"]);
        outcome.Warnings.ShouldBe(["context-overridden /links 4"]);
    }

    [Theory]
    [InlineData("\"ctx/history_origin\": \"2021-01-01T00:00:00Z\"", 3)]
    [InlineData("\"ctx/instruction_narrative\": \"n\"", 3)]
    [InlineData("\"ctx/activity_timing\": \"R4/2022-01-31T10:00:00+01:00/P3M\"", 3)]
    public void GivenContextFamilyWithoutTarget_WhenResolved_ThenContextUnusedAtItsOrdinal(string field, int ordinal) =>
        Resolve(Action, $$"""{ {{Base}}, {{field}}, "ctx/time": "{{Time}}", {{ActionField}} }""").Warnings.ShouldBe([$"context-unused / {ordinal}"]);

    [Fact]
    public void GivenSelfComposerAndSelfSubject_WhenInverted_ThenContextCarriesTheComposerAndTheReferenceFreeSubjectIsOmitted()
    {
        SdtContextInverse.UsesComposerSelf(new PartySelf()).ShouldBeTrue();
        SdtContextInverse.UsesComposerSelf(new PartySelf { ExternalRef = Objects.ObjectHarness.Reference("1", null, "N", "PERSON") }).ShouldBeTrue();
        SdtContextInverse.UsesComposerSelf(new PartyIdentified { Name = "A" }).ShouldBeFalse();
        SdtContextInverse.OmitsSubject(new PartySelf()).ShouldBeTrue();
        SdtContextInverse.OmitsSubject(new PartySelf { ExternalRef = Objects.ObjectHarness.Reference("1", null, "N", "PERSON") }).ShouldBeFalse();
        SdtContextInverse.OmitsSubject(new PartyIdentified { Name = "A" }).ShouldBeFalse();
    }

    [Fact]
    public void GivenATemplateCategoryListedWithoutTerminology_WhenResolved_ThenItIsLocalWithAnAssumedTerminologyWarning()
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Events(category: "at0000", categoryTerminology: "local"), $$"""{ {{Base}}, "ctx/time": "{{Time}}", "sdt_inline.v1/obs/first:0/value": "a" }""");

        outcome.Accepted().ShouldContain("/ category Template " + Local("Inline", "at0000"));
        outcome.Warnings.ShouldBe(["assumed-terminology /category -"]);
    }

    [Fact]
    public void GivenATemplateSettingListedWithoutTerminology_WhenItIsTheDefault_ThenItIsLocalWithAnAssumedTerminologyWarning()
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Events(context: ContextTemplates.LocalSetting()), $$"""{ {{Base}}, "ctx/time": "{{Time}}", "sdt_inline.v1/obs/first:0/value": "a" }""");

        outcome.Accepted().ShouldContain("/ context/setting Template " + Local("Inline", "at0000"));
        outcome.Warnings.ShouldBe(["assumed-terminology /context/setting -"]);
    }

    [Theory]
    [InlineData("Inline")]
    [InlineData("at0000")]
    public void GivenAContextSettingResolvedByAListWithoutTerminology_WhenApplied_ThenItIsLocalWithAnAssumedTerminologyWarning(string setting)
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Events(context: ContextTemplates.LocalSetting()), $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/setting": "{{setting}}", "sdt_inline.v1/obs/first:0/value": "a" }""");

        outcome.Accepted().ShouldContain("/ context/setting Context " + Local("Inline", "at0000"));
        outcome.Warnings.ShouldBe(["assumed-terminology /context/setting 4"]);
    }

    [Fact]
    public void GivenIdNamespaceAndSchemeNoReferenceTakes_WhenResolved_ThenTheyAreUnusedOnceEveryReferenceIsRead()
    {
        ContextOutcome outcome = Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/id_namespace": "N", "ctx/id_scheme": "S", {{ActionField}} }""");

        outcome.Warnings.ShouldBeEmpty();
        Render(outcome.Plan!.UnusedReferenceWarnings()).ShouldBe(["context-unused / 4", "context-unused / 5"]);
    }

    [Fact]
    public void GivenIdNamespaceAndScheme_WhenAnExplicitReferenceReadAfterResolutionTakesTheNamespace_ThenOnlyTheSchemeIsUnused()
    {
        SdtContextPlan plan = Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", "ctx/id_namespace": "N", "ctx/id_scheme": "S", {{ActionField}} }""").Plan!;

        plan.References.TakeNamespace().ShouldBe("N");

        Render(plan.UnusedReferenceWarnings()).ShouldBe(["context-unused / 5"]);
    }

    [Fact]
    public void GivenThreeWarnings_WhenResolvedWithRoomForThemAndTheReservedSlotOrOneLess_ThenOnlyTheSmallerIsRefusedWithDiagnosticLimit()
    {
        string flat = $$"""{ {{Base}}, "ctx/history_origin": "2021-01-01T00:00:00Z", "ctx/instruction_narrative": "n", "ctx/activity_timing": "R4/2022-01-31T10:00:00+01:00/P3M", "ctx/time": "{{Time}}", {{ActionField}} }""";

        Resolve(Action, flat, new SdtFormatOptions { MaxIssues = 4 }).Warnings.ShouldBe(["context-unused / 3", "context-unused / 4", "context-unused / 5"]);
        Resolve(Action, flat, new SdtFormatOptions { MaxIssues = 3 }).Refused().ShouldBe(Issue("diagnostic-limit", "Format limit exceeded.", kind: SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenTheSmallestIssueBudget_WhenResolved_ThenAnyWarningIsRefusedAndNoneIsAccepted()
    {
        Resolve(Action, $$"""{ {{Base}}, "ctx/time": "{{Time}}", {{ActionField}} }""", new SdtFormatOptions { MaxIssues = 1 }).Warnings.ShouldBeEmpty();
        Resolve(Action, $$"""{ {{Base}}, {{ActionField}} }""", new SdtFormatOptions { MaxIssues = 1 }).Refused()
            .ShouldBe(Issue("diagnostic-limit", "Format limit exceeded.", kind: SdtIssueKind.Limit));
    }
    private static string[] Render(IEnumerable<SdtIssue> warnings) =>
        [.. warnings.Select(warning => $"{warning.Code} {warning.Path} {warning.FieldOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}")];
    private static string Local(string display, string code) =>
        $$$"""{"_type":"DV_CODED_TEXT","value":"{{{display}}}","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"},"code_string":"{{{code}}}"}}""";
}