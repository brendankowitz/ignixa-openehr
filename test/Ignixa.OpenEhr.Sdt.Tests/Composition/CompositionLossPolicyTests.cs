// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// The loss policy of design section 6, each case a round trip in both shapes with the exact fragment locations: the
/// smallest addressable typed fragment carries what the fields cannot, and nothing else becomes raw.
/// </summary>
public class CompositionLossPolicyTests
{
    private const string Root = "minimal_observation.en.v1";

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    public static TheoryData<string, string[]> Cases => new()
    {
        { "none", [] },
        { "version-looking hierarchical uid", [$"{Root}/_uid|raw"] },
        { "object version uid", [] },
        { "older rm_version and non-derived child template id", [$"{Root}/minimal:0/_archetype_details|raw"] },
        { "participation with time", [$"{Root}/context/_participation:0|raw"] },
        { "composer reference of an atypical type", [$"{Root}/composer|raw"] },
        { "text value with a hyperlink", [$"{Root}/minimal:0/text|raw"] },
        { "hidden item tree with a non-derived name", [$"{Root}/minimal:0|raw"] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void GivenALossPolicyCase_WhenRoundTripped_ThenOnlyItsFragmentIsRawAndBothShapesRestoreIt(string name, string[] fragments)
    {
        Rm.Composition composition = Case(name);

        string flat = WriteFlat(Observation, composition);

        CompositionWriteTests.Keys(flat).Where(key => key.EndsWith("|raw", StringComparison.Ordinal)).ShouldBe(fragments);
        Canonical(ReadFlat(Observation, flat).Accepted()).ShouldBe(Canonical(composition));
        Canonical(ReadStructured(Observation, WriteStructured(Observation, composition)).Accepted()).ShouldBe(Canonical(composition));
    }

    [Fact]
    public void GivenAnOrdinalWithAnExternalSymbolTheTemplateDoesNotList_WhenRoundTripped_ThenTheValueIsItsOwnFragment()
    {
        WebTemplate allTypes = Template(OptFixtures.AllTypes);
        Rm.Composition composition = Parse(Text("cnf-compositions/query/all_types.composition.json"));
        string[] before = Raw(WriteFlat(allTypes, composition));
        string ordinalKey = CompositionWriteTests.Keys(WriteFlat(allTypes, composition)).Single(key => key.EndsWith("/ordinal|code", StringComparison.Ordinal));
        DvOrdinal ordinal = Find<DvOrdinal>(composition).ShouldHaveSingleItem();
        ordinal.Symbol!.DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "SNOMED-CT" }, CodeString = "999" };

        string flat = WriteFlat(allTypes, composition);

        Raw(flat).Except(before).ShouldBe([ordinalKey[..^"|code".Length] + "|raw"]);
        Canonical(ReadFlat(allTypes, flat).Accepted()).ShouldBe(Canonical(composition));
        Canonical(ReadStructured(allTypes, WriteStructured(allTypes, composition)).Accepted()).ShouldBe(Canonical(composition));
    }

    private static string[] Raw(string flat) => [.. CompositionWriteTests.Keys(flat).Where(key => key.EndsWith("|raw", StringComparison.Ordinal))];

    /// <summary>Every <typeparamref name="T"/> reachable from <paramref name="root"/> through registered attributes.</summary>
    private static List<T> Find<T>(object root)
    {
        var found = new List<T>();
        var pending = new Stack<object>([root]);
        while (pending.TryPop(out object? current))
        {
            if (current is T match)
            {
                found.Add(match);
            }

            if (!RmTypeRegistry.TryGetByClrType(current.GetType(), out RmTypeInfo? info))
            {
                continue;
            }

            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                switch (attribute.Get(current))
                {
                    case null or string:
                        break;
                    case System.Collections.IList list:
                        foreach (object? item in list)
                        {
                            if (item is not null)
                            {
                                pending.Push(item);
                            }
                        }

                        break;
                    case var member when !member.GetType().IsValueType:
                        pending.Push(member);
                        break;
                }
            }
        }

        return found;
    }

    private static Rm.Composition Case(string name)
    {
        Rm.Composition composition = Parse(CompositionReadTests.ObservationCanonical);
        var observation = (Observation)composition.Content![0];
        switch (name)
        {
            case "version-looking hierarchical uid":
                composition.Uid = new HierObjectId { Value = "8f2b1c1e-3d1a-4a7e-9d1e-0c6a2f5b9e11::ehrdb::1" };
                break;
            case "object version uid":
                composition.Uid = new ObjectVersionId { Value = "8f2b1c1e-3d1a-4a7e-9d1e-0c6a2f5b9e11::ehrdb::1" };
                break;
            case "older rm_version and non-derived child template id":
                observation.ArchetypeDetails!.RmVersion = "1.0.2";
                observation.ArchetypeDetails.TemplateId = new TemplateId { Value = Root };
                break;
            case "participation with time":
                composition.Context!.Participations =
                [
                    new Participation
                    {
                        Function = new DvText { Value = "companion" },
                        Performer = new PartyIdentified { Name = "Daniel Duncan" },
                        Time = new DvInterval<DvDateTime> { Lower = new DvDateTime { Value = "2021-10-16T15:16:16Z" }, UpperUnbounded = true, LowerIncluded = true },
                    },
                ];
                break;
            case "composer reference of an atypical type":
                composition.Composer = new PartyIdentified
                {
                    Name = "Dr. House",
                    ExternalRef = new PartyRef { Id = new HierObjectId { Value = "623a8e91" }, Namespace = "DEMOGRAPHIC", Type = "ORGANISATION" },
                };
                break;
            case "text value with a hyperlink":
                ((DvText)Element(observation).Value!).Hyperlink = new DvUri { Value = "https://example.org/a" };
                break;
            case "hidden item tree with a non-derived name":
                observation.Data!.Events![0].Data!.Name = new DvText { Value = "Tree" };
                break;
        }

        return composition;
    }

    private static Element Element(Observation observation) => (Element)((ItemTree)observation.Data!.Events![0].Data!).Items![0];
}
