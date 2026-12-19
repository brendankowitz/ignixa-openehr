// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.Context.ContextHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Context.SdtContextCompositionTests;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>Entry-level context: provider, workflow, action time and state, instruction narrative and activities.</summary>
public class SdtContextEntryTests
{
    private const string Base = "\"ctx/language\": \"en\", \"ctx/territory\": \"US\", \"ctx/composer_name\": \"Silvia Blake\", \"ctx/time\": \"" + Time + "\"";
    private const string Completed = """{"_type":"DV_CODED_TEXT","value":"completed","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"532"}}""";
    private const string ActionValue = "\"minimal_action.en.v1/minimal:0/multimedia\": \"u\", \"minimal_action.en.v1/minimal:0/multimedia|mediatype\": \"text/plain\", \"minimal_action.en.v1/minimal:0/multimedia|size\": 1";
    private const string InstructionEntry = "\"minimal_instruction.en.v1/minimal:0/expiry_time\": \"2021-01-01T00:00:00Z\"";

    private static string[] Entry(ContextOutcome outcome) => [.. outcome.Accepted().Where(line => line.StartsWith("/content", StringComparison.Ordinal))];

    [Fact]
    public void GivenProviderAndWorkflowContext_WhenResolved_ThenEveryEntryTakesThem() =>
        Entry(Resolve(ContextTemplates.Action, $$"""
            { {{Base}}, "ctx/provider_name": "P", "ctx/provider_id": "7", "ctx/id_namespace": "N", "ctx/id_scheme": "S", "ctx/work_flow_id|id": "567", "ctx/work_flow_id|type": "ORGANISATION", "ctx/action_ism_transition_current_state": "532", {{ActionValue}} }
            """)).ShouldBe(
        [
            "/content[0] language Context " + En,
            """/content[0] encoding Default {"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"IANA_character-sets"},"code_string":"UTF-8"}""",
            """/content[0] subject Default {"_type":"PARTY_SELF"}""",
            """/content[0] provider Context {"_type":"PARTY_IDENTIFIED","external_ref":{"_type":"PARTY_REF","namespace":"N","type":"PERSON","id":{"_type":"GENERIC_ID","value":"7","scheme":"S"}},"name":"P"}""",
            """/content[0] workflow_id Context {"_type":"OBJECT_REF","namespace":"N","type":"ORGANISATION","id":{"_type":"GENERIC_ID","value":"567","scheme":"S"}}""",
            "/content[0] time Context " + DateTime(Time),
            "/content[0] ism_transition/current_state Context " + Completed,
        ]);

    [Fact]
    public void GivenExplicitSubjectAndEncoding_WhenResolved_ThenNeitherIsDefaulted() =>
        Entry(Resolve(ContextTemplates.Action, $$"""
            { {{Base}}, "minimal_action.en.v1/minimal:0/subject|name": "S", "minimal_action.en.v1/minimal:0/encoding|code": "UTF-8", "minimal_action.en.v1/minimal:0/encoding|terminology": "IANA_character-sets", "ctx/action_ism_transition_current_state": "532" }
            """)).ShouldNotContain(line => line.Contains(" subject ", StringComparison.Ordinal) || line.Contains(" encoding ", StringComparison.Ordinal));

    [Fact]
    public void GivenActionTimeAndGeneralTime_WhenResolved_ThenTheTargetedOneWinsForActions()
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_time": "2021-05-01T12:00:00Z", "ctx/action_ism_transition_current_state": "532", {{ActionValue}} }""");

        outcome.Accepted().ShouldContain("/content[0] time Context " + DateTime("2021-05-01T12:00:00Z"));
        outcome.Accepted().ShouldContain("/ context/start_time Context " + DateTime(Time));
        outcome.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void GivenExplicitActionTime_WhenResolved_ThenTheActionTimeContextIsOverridden()
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Action, $$"""
            { {{Base}}, "ctx/action_time": "2021-05-01T12:00:00Z", "ctx/action_ism_transition_current_state": "532", "minimal_action.en.v1/minimal:0/time": "2021-05-02T00:00:00Z" }
            """);

        outcome.Accepted().ShouldNotContain(line => line.StartsWith("/content[0] time", StringComparison.Ordinal));
        outcome.Warnings.ShouldBe(["context-overridden /content[0]/time 4"]);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("532")]
    public void GivenCurrentStateByDisplayOrCode_WhenResolved_ThenTheTemplateListGivesTheTerm(string state) =>
        Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_ism_transition_current_state": "{{state}}", {{ActionValue}} }""")
            .Accepted().ShouldContain("/content[0] ism_transition/current_state Context " + Completed);

    [Fact]
    public void GivenCurrentStateOutsideTheTemplateList_WhenResolved_ThenUnresolvedTerm() =>
        Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_ism_transition_current_state": "aborted", {{ActionValue}} }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", ordinal: 4));

    [Fact]
    public void GivenAnUnresolvableCurrentStateShadowedByAnExplicitState_WhenResolved_ThenItIsStillValidatedAndRefused() =>
        Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_ism_transition_current_state": "aborted", "minimal_action.en.v1/minimal:0/ism_transition/current_state|code": "532" }""").Refused()
            .ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", ordinal: 4));

    [Fact]
    public void GivenAResolvableCurrentStateShadowedByAnExplicitState_WhenResolved_ThenOnlyOverridden() =>
        Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_ism_transition_current_state": "completed", "minimal_action.en.v1/minimal:0/ism_transition/current_state|code": "532" }""")
            .Warnings.ShouldBe(["context-overridden /content[0]/ism_transition/current_state 4"]);

    [Fact]
    public void GivenAnUnresolvableCurrentStateWithoutAnyAction_WhenResolved_ThenItIsStillValidatedAndRefused() =>
        Resolve(ContextTemplates.Events(), """{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/action_ism_transition_current_state": "aborted", "sdt_inline.v1/obs/first:0/value": "v" }""")
            .Refused().ShouldBe(Issue("unresolved-term", "Term cannot be resolved.", ordinal: 3));

    [Fact]
    public void GivenACurrentStateOnlyTheCallersRowsResolveWithoutAnyAction_WhenResolved_ThenItIsOnlyUnused() =>
        Resolve(
            ContextTemplates.Events(),
            """{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/action_ism_transition_current_state": "aborted", "sdt_inline.v1/obs/first:0/value": "v" }""",
            new SdtFormatOptions { TerminologyRows = [new("instruction states", "en", "531", "aborted")] })
            .Warnings.ShouldContain("context-unused / 3");

    [Fact]
    public void GivenActionWithoutCurrentStateAndNoUniqueTemplateState_WhenResolved_ThenMissingRequiredNotCompleted() =>
        Resolve(ContextTemplates.Action, $$"""{ {{Base}}, {{ActionValue}} }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", "/content[0]/ism_transition/current_state"));

    [Fact]
    public void GivenStagedTransitionWithoutCurrentState_WhenResolved_ThenTheStateDefaultsOnTheTransition() =>
        Entry(Resolve(ContextTemplates.Action, $$"""{ {{Base}}, "ctx/action_ism_transition_current_state": "532", "minimal_action.en.v1/minimal:0/ism_transition/careflow_step|code": "at0003" }"""))
            .ShouldContain("/content[0]/ism_transition current_state Context " + Completed);

    [Fact]
    public void GivenInstructionNarrativeAndActivityTiming_WhenResolved_ThenTheInstructionAndActivityTakeThem() =>
        Entry(Resolve(ContextTemplates.Instruction, $$"""
            { {{Base}}, "ctx/instruction_narrative": "Take daily", "ctx/activity_timing": "R4/2022-01-31T10:00:00+01:00/P3M", "minimal_instruction.en.v1/minimal:0/current_activity/duration": "PT1M" }
            """)).Where(line => !line.Contains(" language ", StringComparison.Ordinal) && !line.Contains(" encoding ", StringComparison.Ordinal) && !line.Contains(" subject ", StringComparison.Ordinal))
            .ShouldBe(
            [
                """/content[0] narrative Context {"_type":"DV_TEXT","value":"Take daily"}""",
                """/content[0]/activities timing Context {"_type":"DV_PARSABLE","value":"R4/2022-01-31T10:00:00+01:00/P3M","formalism":"timing"}""",
                "/content[0]/activities action_archetype_id Default \"/.*/\"",
            ]);

    [Fact]
    public void GivenExplicitActionArchetypeId_WhenResolved_ThenItIsNotOverwritten() =>
        Entry(Resolve(ContextTemplates.Instruction, $$"""
            { {{Base}}, "ctx/instruction_narrative": "n", "minimal_instruction.en.v1/minimal:0/current_activity/action_archetype_id": "openEHR-EHR-ACTION\\.minimal\\.v1" }
            """)).ShouldNotContain(line => line.Contains("action_archetype_id", StringComparison.Ordinal));

    [Fact]
    public void GivenInstructionWithoutNarrative_WhenResolved_ThenMissingRequired() =>
        Resolve(ContextTemplates.Instruction, $$"""{ {{Base}}, {{InstructionEntry}} }""").Refused()
            .ShouldBe(Issue("missing-required", "Required field missing.", "/content[0]/narrative"));

    [Fact]
    public void GivenComposerAndProviderIds_WhenResolved_ThenTheAssumedReferenceWarningIsCoalescedPerContextField()
    {
        ContextOutcome outcome = Resolve(ContextTemplates.Action, $$"""
            { {{Base}}, "ctx/provider_id": "7", "ctx/id_namespace": "N", "ctx/action_ism_transition_current_state": "532", {{ActionValue}}, "minimal_action.en.v1/minimal:1/multimedia": "v", "minimal_action.en.v1/minimal:1/multimedia|mediatype": "text/plain", "minimal_action.en.v1/minimal:1/multimedia|size": 1 }
            """);

        outcome.Accepted().Count(line => line.Contains(" provider Context", StringComparison.Ordinal)).ShouldBe(2);
        outcome.Warnings.ShouldBe(["assumed-reference / 4"]);
    }
}
