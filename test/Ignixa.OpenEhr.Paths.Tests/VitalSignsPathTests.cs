// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

/// <summary>
/// Paths of the vendored openEHR CNF vital signs template (which embeds blood_pressure.v2), derived from the
/// parsed OPT tree and also written out by hand.
/// </summary>
public class VitalSignsPathTests
{
    private const string Fixture = "valid_templates/all_types/ehrn_vital_signs.v2.opt";

    private const string BloodPressure =
        "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2]";

    private const string Systolic = BloodPressure + "/data[at0001]/events[at0006]/data[at0003]/items[at0004]";

    private static readonly OperationalTemplate Template = Load();

    [Fact]
    public void GivenEveryNodeOfTheTemplate_WhenParsingItsPath_ThenTheSegmentsMatchTheTree()
    {
        var nodes = Walk(Template.Definition, []).ToList();

        // Independently counted from the OPT XML: every C_OBJECT below the definition root.
        nodes.Count.ShouldBe(99);
        foreach (var (steps, _) in nodes)
        {
            var text = string.Concat(steps.Select(s => s.NodeId is null ? $"/{s.Attribute}" : $"/{s.Attribute}[{s.NodeId}]"));
            var result = ArchetypePath.Parse(text);

            result.Issues.ShouldBeEmpty(text);
            var path = result.Path!;
            path.IsAbsolute.ShouldBeTrue();
            path.Segments.Select(s => (s.Attribute!, s.NodeId?.Value)).ShouldBe(steps.Select(s => (s.Attribute, s.NodeId)), text);
            path.Segments.ShouldAllBe(s => s.Name == null && s.Position == null);
        }
    }

    [Theory]
    [InlineData(BloodPressure, "OBSERVATION")]
    [InlineData(BloodPressure + "/data[at0001]/events[at0006]", "EVENT")]
    [InlineData(BloodPressure + "/data[at0001]/events[at1042]", "INTERVAL_EVENT")]
    [InlineData(BloodPressure + "/data[at0001]/events[at1042]/math_function/defining_code", "CODE_PHRASE")]
    [InlineData(Systolic, "ELEMENT")]
    [InlineData(Systolic + "/value", "DV_QUANTITY")]
    [InlineData(BloodPressure + "/protocol[at0011]/items[at1025]", "CLUSTER")]
    [InlineData("/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse.v1]/data[at0002]/events[at0003]", "EVENT")]
    public void GivenHandWrittenTemplatePath_WhenParsing_ThenItNamesExactlyOneTemplateNode(string text, string rmType)
    {
        var path = ArchetypePath.Parse(text).Path.ShouldNotBeNull();

        path.Text.ShouldBe(text);
        Template.FindByPath(text).ShouldHaveSingleItem().RmTypeName.ShouldStartWith(rmType);
    }

    [Fact]
    public void GivenSystolicPath_WhenParsing_ThenSegmentsAndNodeIdsAreExact()
    {
        var path = ArchetypePath.Parse(Systolic).Path.ShouldNotBeNull();

        path.Segments.Select(s => s.Attribute).ShouldBe(["content", "items", "data", "events", "data", "items"]);
        path.Segments.Select(s => s.NodeId!.Value).ShouldBe(
        [
            "openEHR-EHR-SECTION.vital_signs.v1", "openEHR-EHR-OBSERVATION.blood_pressure.v2", "at0001", "at0006", "at0003", "at0004",
        ]);
    }

    [Fact]
    public void GivenCompositionShapedByTheTemplate_WhenSelectingTheSystolicPath_ThenEveryRecordedReadingIsReturned()
    {
        var first = Reading(120);
        var second = Reading(135);
        var observation = new Observation
        {
            ArchetypeNodeId = "openEHR-EHR-OBSERVATION.blood_pressure.v2",
            Name = new DvText { Value = "Blood pressure" },
            Data = new History<ItemStructure>
            {
                ArchetypeNodeId = "at0001",
                Events =
                [
                    new PointEvent<ItemStructure> { ArchetypeNodeId = "at0006", Data = new ItemTree { ArchetypeNodeId = "at0003", Items = [first] } },
                    new PointEvent<ItemStructure> { ArchetypeNodeId = "at0006", Data = new ItemTree { ArchetypeNodeId = "at0003", Items = [second] } },
                ],
            },
        };
        var composition = new Composition
        {
            ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
            Content = [new Section { ArchetypeNodeId = "openEHR-EHR-SECTION.vital_signs.v1", Items = [observation] }],
        };

        var readings = PathReader.Select(composition, ArchetypePath.Parse(Systolic).Path!);

        readings.Select(r => r.Node).ShouldBe([first, second]);
        readings.Select(r => r.Path.Text).ShouldBe(
        [
            "/content[openEHR-EHR-SECTION.vital_signs.v1][1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2][1]/data[at0001]/events[at0006][1]/data[at0003]/items[at0004][1]",
            "/content[openEHR-EHR-SECTION.vital_signs.v1][1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2][1]/data[at0001]/events[at0006][2]/data[at0003]/items[at0004][1]",
        ]);
        readings[0].Parent!.Parent!.RmTypeName.ShouldBe("POINT_EVENT<ITEM_STRUCTURE>");

        static Element Reading(double magnitude) => new()
        {
            ArchetypeNodeId = "at0004",
            Name = new DvText { Value = "Systolic" },
            Value = new DvQuantity { Magnitude = magnitude, Units = "mm[Hg]" },
        };
    }

    private static IEnumerable<(IReadOnlyList<(string Attribute, string? NodeId)> Steps, CObject Node)> Walk(
        CObject parent,
        IReadOnlyList<(string Attribute, string? NodeId)> prefix)
    {
        foreach (var attribute in parent.Children)
        {
            foreach (var child in attribute.Children)
            {
                var nodeId = child is CArchetypeRoot root ? root.ArchetypeId : child.NodeId;
                IReadOnlyList<(string, string?)> steps = [.. prefix, (attribute.RmAttributeName, string.IsNullOrEmpty(nodeId) ? null : nodeId)];
                yield return (steps, child);
                foreach (var entry in Walk(child, steps))
                {
                    yield return entry;
                }
            }
        }
    }

    private static OperationalTemplate Load()
    {
        using var stream = File.OpenRead(Path.Combine([AppContext.BaseDirectory, "cnf", .. Fixture.Split('/')]));
        return OperationalTemplateParser.Parse(stream);
    }
}
