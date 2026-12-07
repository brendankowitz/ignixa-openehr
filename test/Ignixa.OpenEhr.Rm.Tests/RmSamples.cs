// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

/// <summary>Small RM graphs that pass <see cref="RmValidator.Validate"/> with no issues, for tests to break one thing at a time.</summary>
internal static class RmSamples
{
    public static DvText Text(string value) => new() { Value = value };

    public static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    public static DvDateTime DateTime(string value) => new() { Value = value };

    public static Composition Composition() => new()
    {
        Name = Text("Encounter"),
        ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
        Language = Code("ISO_639-1", "en"),
        Territory = Code("ISO_3166-1", "US"),
        Category = new DvCodedText { Value = "event", DefiningCode = Code("openehr", "433") },
        Composer = new PartySelf(),
    };

    public static EventContext Context(string startTime) => new()
    {
        StartTime = DateTime(startTime),
        Setting = new DvCodedText { Value = "other care", DefiningCode = Code("openehr", "238") },
    };

    public static Element Element(DataValue? value = null) => new() { Name = Text("element"), ArchetypeNodeId = "at0002", Value = value };

    public static PointEvent<ItemStructure> PointEvent(string time) => new()
    {
        Name = Text("event"),
        ArchetypeNodeId = "at0003",
        Time = DateTime(time),
        Data = new ItemTree { Name = Text("tree"), ArchetypeNodeId = "at0004" },
    };

    public static Observation Observation(string eventTime = "2026-12-03T10:00:00Z") => new()
    {
        Name = Text("observation"),
        ArchetypeNodeId = "openEHR-EHR-OBSERVATION.test.v1",
        Language = Code("ISO_639-1", "en"),
        Encoding = Code("IANA_character-sets", "UTF-8"),
        Subject = new PartySelf(),
        Data = new History<ItemStructure>
        {
            Name = Text("history"),
            ArchetypeNodeId = "at0005",
            Origin = DateTime("2026-12-03T10:00:00Z"),
            Events = [PointEvent(eventTime)],
        },
    };
}
