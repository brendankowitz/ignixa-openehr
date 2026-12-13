// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>A write plan over <see cref="PlanTemplate"/> with a fixed caller context and literal RM values.</summary>
internal sealed class PlanFixture
{
    public PlanFixture(Templates.OperationalTemplate? template = null)
    {
        Plan = new OpenEhrWritePlan(template ?? PlanTemplate.Template, Diagnostics);
    }

    public SourceDiagnostics Diagnostics { get; } = new();

    public OpenEhrWritePlan Plan { get; }

    public static ConstructionContext Context() =>
        new(
            new PartySelf(),
            new PartySelf(),
            Code("ISO_639-1", "en"),
            Code("ISO_3166-1", "DE"),
            Coded("event", "openehr", "433"),
            Time("2024-01-02T03:04:05Z"),
            Coded("other care", "openehr", "238"),
            PlanTemplate.TemplateId)
        {
            DefaultEncoding = Code("IANA_character-sets", "UTF-8"),
        };

    public static SourceReadOrigin Origin(int line, string name = "mapping") => new(name, new SourceLocation("plan.yml", line, 3));

    public static Rm.CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    public static DvCodedText Coded(string text, string terminology, string code) => new() { Value = text, DefiningCode = Code(terminology, code) };

    public static DvDateTime Time(string value) => new() { Value = value };

    public static DvQuantity Quantity(double magnitude, string units = "mm[Hg]") => new() { Magnitude = magnitude, Units = units };

    public static DvText Text(string value) => new() { Value = value };

    public static ArchetypePath Path(string text) => ArchetypePath.Parse(text).Path!;

    public OpenEhrTarget Target(string path, int line = 1) => Plan.Resolve(Path(path), Origin(line)).ShouldNotBeNull();

    public bool Stage(int line, OpenEhrScope scope, params (string Path, object Value)[] writes) =>
        Plan.Stage(Origin(line), scope, [.. writes.Select(write => new OpenEhrWrite(Target(write.Path, line), write.Value))]);

    public bool Stage(int line, params (string Path, object Value)[] writes) => Stage(line, OpenEhrScope.Root, writes);

    /// <summary>Stages the history origin and one event's time under <paramref name="scope"/>, the mandatory members of a history and an event.</summary>
    public void StageEvent(OpenEhrScope scope, string time = "2024-01-02T03:04:05Z")
    {
        Stage(90, OpenEhrScope.Root, (PlanTemplate.History + "/origin", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        Stage(91, scope, (PlanTemplate.Event, Time(time))).ShouldBeTrue();
    }

    public OpenEhrScope Event(int ordinal) => OpenEhrScope.Root.Enter(Target(PlanTemplate.Event), ordinal);

    public Composition Build(ConstructionContext? context = null)
    {
        var composition = Plan.Build(context ?? Context(), CancellationToken.None);
        return composition.ShouldNotBeNull(string.Join("\n", Diagnostics.Issues));
    }

    public static IReadOnlyList<object> Select(Composition composition, string path) =>
        [.. PathReader.Select(composition, Path(path)).Select(selection => selection.Node)];

    public (string Code, int Line, string? OpenEhrPath)[] Issues() =>
        [.. Diagnostics.Issues.Select(issue => (issue.Code, issue.Line, issue.OpenEhrPath))];
}
