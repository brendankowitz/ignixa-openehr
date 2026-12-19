// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using Ignixa.OpenEhr.Sdt.Tests.Oracle;
using static Ignixa.OpenEhr.Sdt.Tests.Limits.LimitHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// A canary placed in every error channel of a read or write (keys, values, context, terminology, canonical fragments
/// read by the serializer, archetype paths read by Paths, RM identity on write) never comes back: not in an issue's
/// path, code or message, not in a write exception's message or text, and no library exception is chained.
/// </summary>
public class SdtNoEchoTests
{
    private const string Canary = "CANARY7f3a";

    // The field language's words (suffixes, context fields) are lower case.
    private const string CanaryWord = "canary7f3a";

    /// <summary>Each channel: the readback, the FLAT members appended to it, and the refusal code.</summary>
    public static TheoryData<string, string, string> Reads => new()
    {
        { Observation, $",\"minimal/{Canary}\":\"a\"", "unknown-key" },
        { Observation, $",\"minimal/minimal:0/text|{CanaryWord}\":\"a\"", "unknown-suffix" },
        { Observation, $",\"ctx/{CanaryWord}\":\"a\"", "unknown-context" },
        { Observation, $",\"{Canary}/language|code\":\"en\"", "unknown-root" },
        { Observation, $",\"minimal/minimal:0/text\\ud800{Canary}\":\"a\"", "invalid-character" },
        { Observation, $",\"ctx/time\":\"{Canary}\"", "invalid-value" },
        { Observation, $",\"minimal/_link:0|type\":\"t\",\"minimal/_link:0|target\":\"{Canary}\\ud800\",\"minimal/_link:0|meaning\":\"m\"", "invalid-value" },
        { Observation, $",\"ctx/participation_name:0\":\"N\",\"ctx/participation_function:0\":\"f\",\"ctx/participation_mode:0\":\"{Canary}\"", "unresolved-term" },
        { Observation, $",\"minimal/minimal:0/_uid|raw\":{{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"u\",\"{Canary}\":1}}", "invalid-raw" },
        { Observation, $",\"minimal/minimal:0/_uid|raw\":{{\"_type\":\"{Canary}\",\"value\":\"u\"}}", "wrong-type" },
        { Observation, $",\"minimal/_link:0|raw\":{{\"_type\":\"LINK\",\"meaning\":{{\"_type\":\"DV_TEXT\",\"value\":\"m\"}},\"type\":{{\"_type\":\"DV_TEXT\",\"value\":\"t\"}},\"target\":{{\"_type\":\"DV_EHR_URI\",\"value\":{{\"{Canary}\":1}}}}}}", "invalid-raw" },
        { SdtReadLimitTests.MultimediaCase, $",\"minimal/minimal:0/_instruction_details|composition_uid\":\"u::s::1\",\"minimal/minimal:0/_instruction_details|activity_id\":\"a\",\"minimal/minimal:0/_instruction_details|path\":\"/{Canary}[\"", "invalid-path" },
    };

    [Theory]
    [MemberData(nameof(Reads))]
    public void GivenACanaryInAnErrorChannel_WhenReadInEitherShape_ThenTheRefusalNeverRepeatsIt(string caseId, string members, string code)
    {
        var oracleCase = Case(caseId);
        string flat = Wire(oracleCase, false);
        flat = flat[..^1] + members + "}";

        SdtIssue issue = Read(oracleCase, false, flat, Options()).Issues.ShouldHaveSingleItem();

        issue.Code.ShouldBe(code);
        NoCanary(issue);
        if (!members.Contains("\\ud800", StringComparison.Ordinal))
        {
            // The same fields nested as STRUCTURED, read through the other reader.
            SdtIssue structured = Read(oracleCase, true, Structured(flat), Options()).Issues.ShouldHaveSingleItem();
            NoCanary(structured);
        }
    }

    [Fact]
    public void GivenACanaryInTheNullFlavourOfAComposition_WhenWritten_ThenTheWriteExceptionNeverRepeatsIt()
    {
        WebTemplate template = CompositionHarness.Template(OptFixtures.MinimalObservation);
        Rm.Composition composition = CompositionHarness.Parse(CompositionReadTests.ObservationCanonical);
        var element = (Rm.Element)((Rm.ItemTree)((Rm.Observation)composition.Content![0]).Data!.Events![0].Data!).Items![0];
        element.Value = null;
        element.NullFlavour = new Rm.DvCodedText
        {
            Value = Canary,
            DefiningCode = new Rm.CodePhrase { TerminologyId = new Rm.TerminologyId { Value = "openehr" }, CodeString = Canary },
        };

        foreach (bool structured in new[] { false, true })
        {
            SdtWriteException refusal = Should.Throw<SdtWriteException>(() => Write(template, composition, structured));

            refusal.Issue.Code.ShouldBe("unrepresentable");
            NoCanary(refusal);
        }
    }

    [Fact]
    public void GivenACanaryAsTheCompositionArchetype_WhenWritten_ThenTheTemplateMismatchNeverRepeatsIt()
    {
        WebTemplate template = CompositionHarness.Template(OptFixtures.MinimalObservation);
        Rm.Composition composition = CompositionHarness.Parse(CompositionReadTests.ObservationCanonical);
        composition.ArchetypeNodeId = $"openEHR-EHR-COMPOSITION.{Canary}.v1";

        foreach (bool structured in new[] { false, true })
        {
            SdtWriteException refusal = Should.Throw<SdtWriteException>(() => Write(template, composition, structured));

            refusal.Issue.Code.ShouldBe("template-mismatch");
            NoCanary(refusal);
        }
    }

    private static System.Text.Json.JsonElement Write(WebTemplate template, Rm.Composition composition, bool structured) =>
        structured ? new StructuredFormat().Write(composition, template) : new FlatFormat().Write(composition, template);

    private static void NoCanary(SdtIssue issue)
    {
        issue.Path.ShouldNotContain(Canary, Shouldly.Case.Insensitive);
        issue.Code.ShouldNotContain(Canary, Shouldly.Case.Insensitive);
        issue.Message.ShouldNotContain(Canary, Shouldly.Case.Insensitive);
        issue.ToString().ShouldNotContain(Canary, Shouldly.Case.Insensitive);
    }

    private static void NoCanary(SdtWriteException refusal)
    {
        refusal.InnerException.ShouldBeNull();
        refusal.Message.ShouldBe(refusal.Issue.Message);
        refusal.ToString().ShouldNotContain(Canary, Shouldly.Case.Insensitive);
        NoCanary(refusal.Issue);
    }

    /// <summary>The STRUCTURED form of a FLAT readback with appended fields: one object per segment, index as position.</summary>
    private static string Structured(string flat)
    {
        var root = new JsonObject();
        foreach (var (key, value) in JsonNode.Parse(flat)!.AsObject())
        {
            int pipe = key.IndexOf('|', StringComparison.Ordinal);
            string path = pipe < 0 ? key : key[..pipe];
            string? suffix = pipe < 0 ? null : key[pipe..];
            string[] segments = path.Split('/');
            JsonObject current = root;
            for (int index = 0; index < segments.Length; index++)
            {
                string name = segments[index].Split(':')[0];
                if (index == 0)
                {
                    current = (JsonObject)(current[name] ??= new JsonObject());
                    continue;
                }

                var items = (JsonArray)(current[name] ??= new JsonArray(new JsonObject()));
                if (index == segments.Length - 1 && suffix is null)
                {
                    items[0] = value?.DeepClone();
                    break;
                }

                // A bare value that meets a suffix becomes its occurrence's |value carrier.
                current = items[0] as JsonObject ?? (JsonObject)(items[0] = new JsonObject { ["|value"] = items[0]!.DeepClone() })!;
                if (index == segments.Length - 1)
                {
                    current[suffix!] = value?.DeepClone();
                }
            }
        }

        return root.ToJsonString();
    }
}
