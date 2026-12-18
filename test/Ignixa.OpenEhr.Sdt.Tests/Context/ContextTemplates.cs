// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>
/// The templates context resolution is tested against: CNF minimal templates generated with the openEHR rubrics their
/// codes need, and in-memory observations (original MIT test content) with a category of choice, two repeatable point
/// events and optional minimum event offsets.
/// </summary>
internal static class ContextTemplates
{
    /// <summary>The openEHR rubrics of the codes the templates list (categories, ISM states).</summary>
    public static readonly WebTemplateOptions Rubrics = new()
    {
        OpenEhrTermRubrics = new FakeRubrics(("433", "en", "event"), ("431", "en", "persistent"), ("526", "en", "planned"), ("532", "en", "completed")),
    };

    public static WebTemplate Action { get; } = WebTemplateTrees.Generate(OptFixtures.MinimalAction, Rubrics);

    public static WebTemplate Instruction { get; } = WebTemplateTrees.Generate(OptFixtures.MinimalInstruction, Rubrics);

    public static WebTemplate Observation { get; } = WebTemplateTrees.Generate(OptFixtures.MinimalObservation, Rubrics);

    /// <summary>The CNF observation-and-instruction combination, whose category carries no rubric (no label).</summary>
    public static WebTemplate Unlabelled { get; } = WebTemplateTrees.Generate(OptFixtures.ObservationInstruction);

    /// <summary>An observation template of category <paramref name="category"/> whose events take the given minimum offset ranges.</summary>
    /// <param name="category">The openEHR category code: <c>433</c> event or <c>431</c> persistent.</param>
    /// <param name="firstOffset">The <c>offset</c> attribute of the first event (see <see cref="Offset"/>), or empty.</param>
    /// <param name="secondOffset">The <c>offset</c> attribute of the second event, or empty.</param>
    /// <param name="unappliedFirstEvent">When true, the template's constraints override the first event without being applied.</param>
    /// <param name="state">When true, the observation also has a state history whose repeatable event <c>posture</c> holds an element <c>position</c>.</param>
    /// <param name="categoryTerminology">The terminology the category code is listed in; <c>local</c> codes are the composition's own terms (<c>at0000</c> is <c>Inline</c>).</param>
    /// <param name="context">The composition's <c>context</c> attribute, if any (see <see cref="LocalSetting"/>).</param>
    public static WebTemplate Events(
        string category = "433", string firstOffset = "", string secondOffset = "", bool unappliedFirstEvent = false, bool state = false, string categoryTerminology = "openehr", string context = "") =>
        WebTemplateGenerator.Generate(
            OptFixtures.Parse(Composition(
                Root(
                    "OBSERVATION",
                    "openEHR-EHR-OBSERVATION.sdt_events.v1",
                    Single("data", Complex("HISTORY", "at0001", Multiple("events", Event("at0002", firstOffset) + Event("at0005", secondOffset)), lower: 1), 1, 1)
                    + (state ? Single("state", Complex("HISTORY", "at0006", Multiple("events", Event("at0007", string.Empty, "at0008", "at0009")), lower: 1), 0, 1) : string.Empty),
                    Term("at0000", "Obs") + Term("at0001", "History") + Term("at0002", "First") + Term("at0003", "Tree") + Term("at0004", "Value") + Term("at0005", "Second")
                    + Term("at0006", "State history") + Term("at0007", "Posture") + Term("at0008", "State tree") + Term("at0009", "Position")),
                Single("category", CodedText(categoryTerminology, category), 1, 1) + context,
                constraints: unappliedFirstEvent
                    ? $"<attributes><rm_attribute_name>events</rm_attribute_name><children><rm_type_name>POINT_EVENT</rm_type_name>{Occurrences(0, 1)}<node_id>at0002</node_id></children>"
                        + "<differential_path>/content[openEHR-EHR-OBSERVATION.sdt_events.v1]/data[at0001]</differential_path></attributes>"
                    : string.Empty)),
            Rubrics);

    /// <summary>
    /// An event's <c>offset</c> constrained to a <c>DV_DURATION</c> whose value lies in [<paramref name="lower"/>, ..),
    /// excluded when <paramref name="included"/> is false; a <see langword="null"/> lower bound is unbounded.
    /// </summary>
    public static string Offset(string? lower, bool included = true) =>
        Single(
            "offset",
            Complex(
                "DV_DURATION",
                string.Empty,
                Single(
                    "value",
                    $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>DURATION</rm_type_name>{Occurrences(1, 1)}<node_id /><item xsi:type="C_DURATION"><range>"""
                    + $"<lower_included>{(included && lower is not null ? "true" : "false")}</lower_included><upper_included>false</upper_included>"
                    + $"<lower_unbounded>{(lower is null ? "true" : "false")}</lower_unbounded><upper_unbounded>true</upper_unbounded>"
                    + (lower is null ? string.Empty : $"<lower>{lower}</lower>")
                    + "</range></item></children>",
                    1,
                    1),
                lower: 1),
            1,
            1);

    /// <summary>A composition <c>context</c> whose setting lists the composition's own local code <c>at0000</c> (<c>Inline</c>), without a terminology in the web template.</summary>
    public static string LocalSetting() =>
        Single("context", Complex("EVENT_CONTEXT", string.Empty, Single("setting", CodedText("local", "at0000"), 1, 1)), 0, 1);
    /// <summary>An <c>offset</c> whose duration has no range a minimum could be read from.</summary>
    public static string UnreadableOffset() =>
        Single("offset", Complex("DV_DURATION", string.Empty, lower: 1), 1, 1);

    private static string Event(string nodeId, string offset, string treeId = "at0003", string elementId = "at0004") =>
        Complex("POINT_EVENT", nodeId, offset + Single("data", Complex("ITEM_TREE", treeId, Multiple("items", Element(elementId)), lower: 1), 1, 1), lower: 0, upper: null);
}
