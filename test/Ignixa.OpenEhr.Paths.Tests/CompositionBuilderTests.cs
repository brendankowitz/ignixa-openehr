// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using CodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;

namespace Ignixa.OpenEhr.Paths.Tests;

public class CompositionBuilderTests
{
    private const string PinnedObservation =
        "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2]";
    private const string OriginalObservation = "/content[openEHR-EHR-OBSERVATION.ignixa_bp_position.v1]";
    private const string History = "/data[at0001]";
    private const string PinnedEvent = PinnedObservation + History + "/events[at0006]";
    private const string OriginalEvent = OriginalObservation + History + "/events[at0002]";
    private const string Systolic = "data[at0003]/items[at0004]";
    private const string NullFlavourPath = Systolic + "/null_flavour";
    private const string Diastolic = "data[at0003]/items[at0005]";
    private const string Position = "state[at0007]/items[at0008]/value";
    private const string MinimalInstructionPath = "/content[openEHR-EHR-INSTRUCTION.minimal.v1]";
    private static readonly string[] MinimalInstructionFixture = ["cnf", "valid_templates", "minimal", "minimal_instruction.opt"];
    private static readonly string[] PinnedFixture = ["cnf", "valid_templates", "all_types", "ehrn_vital_signs.v2.opt"];
    private static readonly OperationalTemplate Pinned = Load(PinnedFixture);
    private static readonly OperationalTemplate Original = Load("TestData", "BloodPressurePosition.opt");
    private const string ValidationSection = "/content[openEHR-EHR-SECTION.validation_section_test.v0";
    private static readonly string[] SectionFixture = ["cnf", "valid_templates", "validation", "cardinality_of_section.opt"];
    private const string PinnedPulse = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse.v1]";
    private const string PinnedPulseEvent = PinnedPulse + "/data[at0002]/events[at0003]";
    private const string PinnedPulseRate = PinnedPulseEvent + "/data[at0001]/items[at0004]";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenR6cPulseNameWithOneMissingTerm_WhenBinding_ThenOnlyAnExplicitLabelCanSelectTheKnownCode(bool selectName)
    {
        var template = ModifyFixture(PinnedFixture, (document, ns) =>
        {
            var pulse = document.Descendants(ns + "children").Single(node =>
                (string?)node.Element(ns + "archetype_id")?.Element(ns + "value") == "openEHR-EHR-OBSERVATION.pulse.v1");
            pulse.Elements(ns + "term_definitions").Single(term => (string?)term.Attribute("code") == "at1027").Remove();
        });

        if (!selectName)
        {
            FailsAt(BuildPulseRate(template, PinnedPulseRate), PinnedPulseRate + "/name");
            return;
        }

        const string path = PinnedPulseRate + "[name/value='Pulse Rate']";
        var name = PathReader.Select(Successful(BuildPulseRate(template, path)), Parse(path)).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<Element>().Name.ShouldBeOfType<DvCodedText>();
        name.Value.ShouldBe("Pulse Rate");
        name.DefiningCode!.TerminologyId!.Value.ShouldBe("local");
        name.DefiningCode.CodeString.ShouldBe("at1026");
    }

    [Theory]
    [InlineData("Pulse Rate", "at1026")]
    [InlineData("Heart Rate", "at1027")]
    public void GivenPinnedCodeOnlyPulseName_WhenSelectingScopedLabel_ThenTheMatchingCodeIsMaterialized(string label, string code)
    {
        var path = $"{PinnedPulseRate}[name/value='{label}']";
        var composition = Successful(BuildPulseRate(Pinned, path));
        var name = PathReader.Select(composition, Parse(path)).ShouldHaveSingleItem().Node
            .ShouldBeOfType<Element>().Name.ShouldBeOfType<DvCodedText>();

        name.Value.ShouldBe(label);
        name.DefiningCode!.TerminologyId!.Value.ShouldBe("local");
        name.DefiningCode.CodeString.ShouldBe(code);
    }

    [Theory]
    [InlineData("multiple labels")]
    [InlineData("missing labels")]
    [InlineData("external terminology")]
    [InlineData("shared label")]
    public void GivenPinnedCodeOnlyPulseName_WhenNoUniqueLabelCanBeDerived_ThenItDoesNotBecomePlainText(string scenario)
    {
        var template = scenario == "multiple labels" ? Pinned : ModifyFixture(PinnedFixture, (document, ns) =>
        {
            const string pulseId = "openEHR-EHR-OBSERVATION.pulse.v1";
            var pulse = document.Descendants(ns + "children").Single(node =>
                (string?)node.Element(ns + "archetype_id")?.Element(ns + "value") == pulseId);
            if (scenario == "missing labels")
            {
                pulse.Elements(ns + "term_definitions").Where(term => (string?)term.Attribute("code") is "at1026" or "at1027").Remove();
            }
            else if (scenario == "external terminology")
            {
                pulse.Descendants(ns + "code_list").Single(code => code.Value == "at1026").Parent!
                    .Element(ns + "terminology_id")!.Element(ns + "value")!.Value = "external";
            }
            else
            {
                pulse.Elements(ns + "term_definitions").Single(term => (string?)term.Attribute("code") == "at1027")
                    .Elements(ns + "items").Single(item => (string?)item.Attribute("id") == "text").Value = "Pulse Rate";
            }
        });

        var path = scenario == "shared label" ? PinnedPulseRate + "[name/value='Pulse Rate']" : PinnedPulseRate;
        FailsAt(BuildPulseRate(template, path), PinnedPulseRate + "/name");
    }

    private static CompositionBuilder BuildPulseRate(OperationalTemplate template, string path)
    {
        var builder = new CompositionBuilder(template, Context(template));
        builder.SetValue(builder.Bind(Parse(PinnedPulse + "/data[at0002]")), Parse("origin"), Time("2026-01-01T09:00:00Z"));
        builder.SetValue(builder.Bind(Parse(PinnedPulseEvent)), Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
        builder.SetValue(builder.Bind(Parse(path)), Parse("value"), new DvQuantity { Magnitude = 72, Units = "/min" });
        return builder;
    }

    [Theory]
    [InlineData("whole")]
    [InlineData("component")]
    [InlineData("boxed int")]
    public void GivenR6bPinnedCount_WhenWritingMagnitude_ThenOnlyLongStorageIsAccepted(string form)
    {
        const string owner = "/context/other_context[at0001]/items[openEHR-EHR-CLUSTER.ehrn_metadata.v0]/items[at0001]";
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        var handle = builder.Bind(Parse(owner));
        if (form == "whole")
        {
            builder.SetValue(handle, Parse("value"), new DvCount { Magnitude = 5L });
        }
        else
        {
            builder.SetValue(handle, Parse("value/magnitude"), form == "boxed int" ? (object)5 : 5L);
        }

        if (form == "boxed int")
        {
            var result = builder.Finalize();
            result.Composition.ShouldBeNull();
            result.Issues.ShouldContain(issue => issue.Path == owner + "/value/magnitude"
                && issue.Message.Contains("Integer64", StringComparison.Ordinal));
        }
        else
        {
            PathReader.Select(Successful(builder), Parse(owner + "/value")).ShouldHaveSingleItem()
                .Node.ShouldBeOfType<DvCount>().Magnitude.ShouldBe(5L);
        }
    }

    [Fact]
    public void GivenR6bMultipleNamesOnOneEvent_WhenReusingAKeyWithAnotherName_ThenTheConflictIsReported()
    {
        var template = ModifyFixture(PinnedFixture, (document, ns) =>
        {
            var observation = document.Descendants(ns + "children").Single(node =>
                (string?)node.Element(ns + "archetype_id")?.Element(ns + "value") == "openEHR-EHR-OBSERVATION.blood_pressure.v2");
            var @event = observation.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "node_id") == "at0006");
            @event.Add(NameMember(ns, "DV_TEXT", "Morning", "Evening"));
        });
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, PinnedObservation);
        const string secondPath = PinnedEvent + "[name/value='Evening']";
        foreach (var path in new[] { PinnedEvent + "[name/value='Morning']", secondPath })
        {
            var reading = builder.Bind(Parse(path), new OccurrenceKey("same-reading"));
            builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
            builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        }

        FailsAt(builder, secondPath);
    }

    [Fact]
    public void GivenR6bBrokenNameReference_WhenBuildingAnObservation_ThenItCannotFallBackToItsTerm()
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var observation = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "OBSERVATION");
            var reference = ConstraintObject(ns, "ARCHETYPE_INTERNAL_REF", "DV_TEXT");
            reference.Add(new XElement(ns + "target_path", "/data[at9999]/name"));
            observation.Add(Member(ns, "name", 1, reference));
        });
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));

        FailsAt(builder, OriginalObservation + "/name");
    }

    [Fact]
    public void GivenR6bCodedNameConstraint_WhenBindingByItsExplicitName_ThenTheCodedNameIsMaterialized()
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var observation = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "OBSERVATION");
            var name = NameMember(ns, "DV_CODED_TEXT", "Pressure by cuff");
            var code = ConstraintObject(ns, "C_CODE_PHRASE", "CODE_PHRASE");
            code.Add(new XElement(ns + "terminology_id", new XElement(ns + "value", "local")),
                new XElement(ns + "code_list", "at0042"));
            name.Element(ns + "children")!.Add(Member(ns, "defining_code", 1, code));
            observation.Add(name);
        });
        const string path = OriginalObservation + "[name/value='Pressure by cuff']";
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, path);
        var reading = builder.Bind(Parse(path + History + "/events[at0002]"));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"));
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        var observation = PathReader.Select(Successful(builder), Parse(path)).ShouldHaveSingleItem().Node.ShouldBeOfType<Observation>();

        var name = observation.Name.ShouldBeOfType<DvCodedText>();
        name.Value.ShouldBe("Pressure by cuff");
        name.DefiningCode!.CodeString.ShouldBe("at0042");
        name.DefiningCode.TerminologyId!.Value.ShouldBe("local");
    }

    [Theory]
    [InlineData("ISO8601_DATE_TIME")]
    [InlineData("Iso8601_date_time")]
    public void GivenR6bIsoNamedComplexObject_WhenWritingEventTime_ThenTheLexicalValueIsPreserved(string type)
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var @event = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "POINT_EVENT");
            var time = @event.Elements(ns + "attributes")
                .Single(attribute => (string?)attribute.Element(ns + "rm_attribute_name") == "time").Element(ns + "children")!;
            time.Add(Member(ns, "value", 1, ConstraintObject(ns, "C_COMPLEX_OBJECT", type)));
        });
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, OriginalObservation);
        var reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse("time/value"), "2026-01-01T09:01:00Z");

        PathReader.Select(Successful(builder), Parse(OriginalEvent + "/time")).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<DvDateTime>().Value.ShouldBe("2026-01-01T09:01:00Z");
    }

    [Fact]
    public void GivenUnappliedPositionOverride_WhenFinalizing_ThenTheParserWarningPreventsConstruction()
    {
        var template = ModifyOriginal((document, _) => document.Root!.Add(
            XElement.Load(Path.Combine(AppContext.BaseDirectory, "TestData", "UnappliedPositionOverride.xml"))));
        var warning = template.Issues.ShouldHaveSingleItem();
        warning.Code.ShouldBe("unapplied-template-constraint");
        warning.LineNumber.ShouldBeGreaterThan(0);
        warning.LinePosition.ShouldBeGreaterThan(0);
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
        builder.SetValue(reading, Parse(Position), new DvText { Value = "Standing" });

        var result = builder.Finalize();
        result.Composition.ShouldBeNull();
        result.Issues.ShouldContain(issue => issue.Path == "/"
            && issue.Message.Contains($"{warning.LineNumber}:{warning.LinePosition}", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenContextAccuracyWithNonRmPayload_WhenFinalizing_ThenTheLogicalMemberPathIsReported()
    {
        var context = Context(Original);
        context.StartTime!.Accuracy = new ArraySegment<byte>([1, 2, 3]);

        FailsAt(new CompositionBuilder(Original, context), "/context/start_time/accuracy");
    }

    [Fact]
    public void GivenContextAccuracyAsDuration_WhenFinalizing_ThenTheLogicalValueIsCopied()
    {
        var context = Context(Original);
        var duration = new DvDuration { Value = "PT2S" };
        context.StartTime!.Accuracy = duration;

        var copied = Successful(new CompositionBuilder(Original, context)).Context!.StartTime!.Accuracy.ShouldBeOfType<DvDuration>();
        duration.Value = "PT9S";
        copied.Value.ShouldBe("PT2S");
    }

    [Theory]
    [InlineData("Validation section test #2", true)]
    [InlineData("Validation section test #5", true)]
    [InlineData("Validation section test", false)]
    [InlineData("Validation section test #6", false)]
    public void GivenPinnedSections_WhenBindingByName_ThenOnlyExplicitNamesMatch(string name, bool admitted)
    {
        var template = Load(SectionFixture);
        var path = $"{ValidationSection} and name/value='{name}']";
        var builder = new CompositionBuilder(template, Context(template) with { Language = Code("ISO_639-1", "ru") });
        builder.Bind(Parse(path));

        if (admitted)
        {
            var section = PathReader.Select(Successful(builder), Parse(path)).ShouldHaveSingleItem().Node.ShouldBeOfType<Section>();
            section.Name!.Value.ShouldBe(name);
        }
        else
        {
            FailsAt(builder, path);
        }
    }

    [Fact]
    public void GivenMultipleNamesOnOneAlternative_WhenNoNameIsSelected_ThenNoneIsInvented()
    {
        var template = ModifyFixture(SectionFixture, (doc, ns) =>
        {
            foreach (var alternative in doc.Descendants(ns + "list")
                .Where(list => list.Value.StartsWith("Validation section test #", StringComparison.Ordinal) && list.Value != "Validation section test #2")
                .Select(list => list.Ancestors(ns + "children").Last()).ToList())
            {
                alternative.Remove();
            }

            doc.Descendants(ns + "list").Single(list => list.Value == "Validation section test #2")
                .AddAfterSelf(new XElement(ns + "list", "Another valid name"));
        });
        var builder = new CompositionBuilder(template, Context(template) with { Language = Code("ISO_639-1", "ru") });
        builder.Bind(Parse(ValidationSection + "]"));

        var result = builder.Finalize();
        result.Composition.ShouldBeNull();
        result.Issues.ShouldContain(issue => issue.Path == ValidationSection + "]/name"
            && issue.Message.Contains("name/value", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not a real")]
    [InlineData(0.5d)]
    public void GivenPinnedSpo2WithRealAccuracy_WhenWritingDirectly_ThenOnlyDoubleIsAccepted(object accuracy)
    {
        const string observation = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]";
        const string eventPath = observation + History + "/events[at0002]";
        const string valuePath = "data[at0003]/items[at0006]/value";
        var template = ModifyFixture(PinnedFixture, (document, ns) =>
        {
            var numerator = document.Descendants(ns + "attributes").Single(attribute =>
                (string?)attribute.Element(ns + "rm_attribute_name") == "numerator"
                && (string?)attribute.Parent?.Element(ns + "rm_type_name") == "DV_PROPORTION"
                && attribute.Ancestors(ns + "children").Any(node =>
                    (string?)node.Element(ns + "archetype_id")?.Element(ns + "value") == "openEHR-EHR-OBSERVATION.pulse_oximetry.v1"));
            numerator.AddAfterSelf(Member(ns, "accuracy", 1, new XElement(numerator.Element(ns + "children")!)));
        });
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, observation);
        var reading = builder.Bind(Parse(eventPath));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
        builder.SetValue(reading, Parse(valuePath + "/numerator"), 98d);
        builder.SetValue(reading, Parse(valuePath + "/denominator"), 100d);
        builder.SetValue(reading, Parse(valuePath + "/type"), 2);
        builder.SetValue(reading, Parse(valuePath + "/accuracy"), accuracy);

        if (accuracy is double expected)
        {
            PathReader.Select(Successful(builder), Parse($"{eventPath}/{valuePath}")).ShouldHaveSingleItem()
                .Node.ShouldBeOfType<DvProportion>().Accuracy.ShouldBeOfType<double>().ShouldBe(expected);
        }
        else
        {
            FailsAt(builder, $"{eventPath}/{valuePath}/accuracy");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenPinnedSpo2_WhenWritingAdlPrimitiveConstraints_ThenStorageTypesArePreserved(bool whole)
    {
        const string observation = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]";
        const string eventPath = observation + History + "/events[at0002]";
        const string valuePath = "data[at0003]/items[at0006]/value";
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        SetOrigin(builder, observation);
        var reading = builder.Bind(Parse(eventPath));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
        if (whole)
        {
            builder.SetValue(reading, Parse(valuePath), new DvProportion { Numerator = 98d, Denominator = 100d, Type = 2 });
        }
        else
        {
            builder.SetValue(reading, Parse(valuePath + "/numerator"), 98d);
            builder.SetValue(reading, Parse(valuePath + "/denominator"), 100d);
            builder.SetValue(reading, Parse(valuePath + "/type"), 2);
        }

        var value = PathReader.Select(Successful(builder), Parse($"{eventPath}/{valuePath}")).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<DvProportion>();
        value.Numerator.ShouldBe(98d);
        value.Denominator.ShouldBe(100d);
        value.Type.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenPinnedQuantity_WhenWritingDeclaredPrecision_ThenItIsPreservedInBothWriteForms(bool whole)
    {
        var builder = PinnedReading(out var reading);
        const string path = $"{Systolic}/value";
        if (whole)
        {
            var pressure = Quantity(120);
            pressure.Precision = 0;
            builder.SetValue(reading, Parse(path), pressure);
        }
        else
        {
            builder.SetValue(reading, Parse(path + "/magnitude"), 120d);
            builder.SetValue(reading, Parse(path + "/units"), "mm[Hg]");
            builder.SetValue(reading, Parse(path + "/precision"), 0);
        }

        var pressureValue = PathReader.Select(Successful(builder), Parse($"{PinnedEvent}/{path}")).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<DvQuantity>();

        pressureValue.Precision.ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenPinnedQuantity_WhenWritingUndeclaredUnitsSystem_ThenItIsRejectedInBothWriteForms(bool whole)
    {
        var builder = PinnedReading(out var reading);
        const string path = $"{Systolic}/value";
        if (whole)
        {
            var pressure = Quantity(120);
            pressure.UnitsSystem = "UCUM";
            builder.SetValue(reading, Parse(path), pressure);
        }
        else
        {
            builder.SetValue(reading, Parse(path + "/units_system"), "UCUM");
        }

        FailsAt(builder, $"{PinnedEvent}/{path}/units_system");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("undeclared")]
    public void GivenWholeCodedText_WhenWritingNestedCode_ThenOnlyAdmittedMembersAreAccepted(string? preferredTerm)
    {
        var builder = OriginalReading(out var reading, WithValueAlternative("DV_CODED_TEXT"));
        var coded = Coded("146", "mean");
        coded.DefiningCode!.PreferredTerm = preferredTerm;
        var relative = $"{Systolic}/value";
        builder.SetValue(reading, Parse(relative), coded, "DV_CODED_TEXT");

        if (preferredTerm is null)
        {
            var value = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{relative}")).ShouldHaveSingleItem()
                .Node.ShouldBeOfType<DvCodedText>();
            value.DefiningCode!.CodeString.ShouldBe("146");
            value.DefiningCode.TerminologyId!.Value.ShouldBe("openehr");
        }
        else
        {
            FailsAt(builder, $"{OriginalEvent}/{relative}/defining_code/preferred_term");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenExplicitlyForbiddenMandatoryMember_WhenWriting_ThenProhibitionWinsInBothWriteForms(bool whole)
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var quantity = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "DV_QUANTITY");
            quantity.Add(Member(ns, "units", upper: 0));
        });
        var builder = OriginalReading(out var reading, template);
        if (whole)
        {
            builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
        }
        else
        {
            builder.SetValue(reading, Parse($"{Systolic}/value/units"), "mm[Hg]");
        }

        FailsAt(builder, $"{OriginalEvent}/{Systolic}/value/units");
    }

    [Fact]
    public void GivenMinimalInstruction_WhenWritingRequiredNarrative_ThenItIsAcceptedAtItsExactOwner()
    {
        var template = Load(MinimalInstructionFixture);
        var builder = new CompositionBuilder(template, Context(template));
        builder.SetValue(builder.Bind(Parse(MinimalInstructionPath)), Parse("narrative"), new DvText { Value = "Record a reading" });

        var instruction = PathReader.Select(Successful(builder), Parse(MinimalInstructionPath)).ShouldHaveSingleItem().Node.ShouldBeOfType<Instruction>();

        instruction.Narrative!.Value.ShouldBe("Record a reading");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenInstruction_WhenWritingUndeclaredOptionalOrForbiddenMandatoryField_ThenTheWriteIsRejected(bool forbidNarrative)
    {
        var template = forbidNarrative
            ? ModifyFixture(MinimalInstructionFixture, (document, ns) =>
                document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "INSTRUCTION")
                    .Add(Member(ns, "narrative", upper: 0)))
            : Load(MinimalInstructionFixture);
        var builder = new CompositionBuilder(template, Context(template));
        var handle = builder.Bind(Parse(MinimalInstructionPath));
        builder.SetValue(handle, Parse("narrative"), new DvText { Value = "Record a reading" });
        if (!forbidNarrative)
        {
            builder.SetValue(handle, Parse("expiry_time"), Time("2026-01-01T09:00:00Z"));
        }

        FailsAt(builder, $"{MinimalInstructionPath}/{(forbidNarrative ? "narrative" : "expiry_time")}");
    }

    [Theory]
    [InlineData("253", "unknown")]
    [InlineData("271", "no information")]
    [InlineData("272", "masked")]
    [InlineData("273", "not applicable")]
    public void GivenUndeclaredNullFlavour_WhenWrittenAlone_ThenTheTypedFlavourIsMaterialized(string code, string rubric)
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse(NullFlavourPath), Coded(code, rubric));

        var element = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{Systolic}")).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<Element>();

        element.Value.ShouldBeNull();
        var flavour = element.NullFlavour.ShouldNotBeNull();
        flavour.DefiningCode.ShouldNotBeNull().CodeString.ShouldBe(code);
        flavour.DefiningCode.TerminologyId!.Value.ShouldBe("openehr");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GivenNullFlavourAndValue_WhenBothAreWritten_ThenTheConflictIsPositionedInEitherOrder(bool nullFlavourFirst, bool wholeValue)
    {
        var builder = OriginalReading(out var reading);
        if (nullFlavourFirst)
        {
            builder.SetValue(reading, Parse(NullFlavourPath), Coded("253", "unknown"));
        }

        WriteSystolic(builder, reading, wholeValue);
        if (!nullFlavourFirst)
        {
            builder.SetValue(reading, Parse(NullFlavourPath), Coded("253", "unknown"));
        }

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Path.ShouldBe($"{OriginalEvent}/{Systolic}/null_flavour");
        issue.Message.ShouldContain($"{OriginalEvent}/{Systolic}/value");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenDeclaredNullFlavour_WhenWritten_ThenTheDeclarationIsHonouredAndStillExcludesValue(bool withValue)
    {
        var template = ModifyOriginal((document, ns) => SystolicElement(document, ns)
            .Add(Member(ns, "null_flavour", 1, ConstraintObject(ns, "C_COMPLEX_OBJECT", "DV_CODED_TEXT"))));
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(NullFlavourPath), Coded("272", "masked"));
        if (withValue)
        {
            WriteSystolic(builder, reading, wholeValue: true);
            FailsAt(builder, $"{OriginalEvent}/{Systolic}/null_flavour");
        }
        else
        {
            PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{NullFlavourPath}")).ShouldHaveSingleItem()
                .Node.ShouldBeOfType<DvCodedText>();
        }
    }

    [Fact]
    public void GivenDeclaredNullFlavourWithForbiddenCode_WhenWritingACode_ThenTheDeclaredConstraintStillApplies()
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var flavour = ConstraintObject(ns, "C_COMPLEX_OBJECT", "DV_CODED_TEXT");
            flavour.Add(Member(ns, "defining_code", upper: 0));
            SystolicElement(document, ns).Add(Member(ns, "null_flavour", 1, flavour));
        });
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(NullFlavourPath), Coded("253", "unknown"));

        FailsAt(builder, $"{OriginalEvent}/{NullFlavourPath}/defining_code");
    }

    [Theory]
    [InlineData("openehr", "999", "defining_code/code_string")]
    [InlineData("local", "253", "defining_code/terminology_id/value")]
    public void GivenDeclaredUnconstrainedNullFlavour_WhenWritingANonMember_ThenTheNullFlavoursAreStillEnforced(
        string terminology, string code, string member)
    {
        var template = ModifyOriginal((document, ns) => SystolicElement(document, ns)
            .Add(Member(ns, "null_flavour", 1, ConstraintObject(ns, "C_COMPLEX_OBJECT", "DV_CODED_TEXT"))));
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(NullFlavourPath), new DvCodedText { Value = "flavour", DefiningCode = Code(terminology, code) });

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Path.ShouldBe($"{OriginalEvent}/{NullFlavourPath}/{member}");
        issue.Message.ShouldNotContain(code);
    }

    [Fact]
    public void GivenDeclaredNullFlavourCodeComponents_WhenWritingANonMember_ThenTheNullFlavoursAreStillEnforced()
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var flavour = ConstraintObject(ns, "C_COMPLEX_OBJECT", "DV_CODED_TEXT");
            var code = ConstraintObject(ns, "C_COMPLEX_OBJECT", "CODE_PHRASE");
            code.Add(Member(ns, "terminology_id", 1, ConstraintObject(ns, "C_COMPLEX_OBJECT", "TERMINOLOGY_ID")));
            flavour.Add(Member(ns, "defining_code", 1, code));
            SystolicElement(document, ns).Add(Member(ns, "null_flavour", 1, flavour));
        });
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(NullFlavourPath + "/value"), "flavour");
        builder.SetValue(reading, Parse(NullFlavourPath + "/defining_code/terminology_id/value"), "openehr");
        builder.SetValue(reading, Parse(NullFlavourPath + "/defining_code/code_string"), "999");

        FailsAt(builder, $"{OriginalEvent}/{NullFlavourPath}/defining_code/code_string");
    }

    [Fact]
    public void GivenProhibitedNullFlavour_WhenWritten_ThenTheProhibitionIsReported()
    {
        var template = ModifyOriginal((document, ns) => SystolicElement(document, ns).Add(Member(ns, "null_flavour", upper: 0)));
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse(NullFlavourPath), Coded("253", "unknown"));

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Path.ShouldBe($"{OriginalEvent}/{NullFlavourPath}");
        issue.Message.ShouldContain("prohibits");
    }

    [Theory]
    [InlineData("local", "253", "defining_code/terminology_id/value")]
    [InlineData("openehr", "999", "defining_code/code_string")]
    [InlineData("openehr", "", "defining_code/code_string")]
    [InlineData("openehr", "254", "defining_code/code_string")]
    [InlineData(null, null, "defining_code")]
    public void GivenNullFlavourOutsideTheOpenEhrNullFlavours_WhenWritten_ThenTheOffendingMemberIsReported(
        string? terminology, string? code, string member)
    {
        var builder = OriginalReading(out var reading);
        var flavour = new DvCodedText { Value = "flavour" };
        if (terminology is not null)
        {
            flavour.DefiningCode = Code(terminology, code!);
        }

        builder.SetValue(reading, Parse(NullFlavourPath), flavour);

        FailsAt(builder, $"{OriginalEvent}/{NullFlavourPath}/{member}");
    }

    [Theory]
    [InlineData("text")]
    [InlineData("component")]
    [InlineData("preferred_term")]
    public void GivenUndeclaredNullFlavour_WhenWrittenOutsideAWholeCodedFlavour_ThenItIsRefused(string form)
    {
        var builder = OriginalReading(out var reading);
        switch (form)
        {
            case "text":
                builder.SetValue(reading, Parse(NullFlavourPath), new DvText { Value = "unknown" });
                break;
            case "component":
                builder.SetValue(reading, Parse(NullFlavourPath + "/defining_code/code_string"), "253");
                break;
            default:
                var flavour = Coded("253", "unknown");
                flavour.DefiningCode!.PreferredTerm = "unknown";
                builder.SetValue(reading, Parse(NullFlavourPath), flavour);
                break;
        }

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        result.Issues.ShouldNotBeEmpty();
        result.Issues.ShouldAllBe(issue => issue.Path.StartsWith($"{OriginalEvent}/{NullFlavourPath}", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenUndeclaredNullFlavour_WhenWritingOtherOptionalMembers_ThenTheyAreStillRefused()
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse($"{Systolic}/null_reason"), new DvText { Value = "not measured" });

        FailsAt(builder, $"{OriginalEvent}/{Systolic}/null_reason");
    }

    [Theory]
    [InlineData("logical")]
    [InlineData("storage")]
    [InlineData("nested")]
    [InlineData("wrong-bound")]
    public void GivenConstrainedQuantityInterval_WhenWritingWholeValue_ThenOnlyQuantityBoundsReachStorage(string input)
    {
        var builder = OriginalReading(out var reading, WithQuantityInterval());
        var lower = Quantity(80);
        var upper = Quantity(120);
        var storage = new DvInterval<DvOrdered>
        {
            Lower = input == "wrong-bound" ? new DvCount { Magnitude = 80 } : lower,
            Upper = upper,
            LowerIncluded = true,
        };
        var quantityPath = $"{Systolic}/value";
        var rangePath = $"{quantityPath}/normal_range";
        if (input == "nested")
        {
            var quantity = Quantity(100);
            quantity.NormalRange = storage;
            builder.SetValue(reading, Parse(quantityPath), quantity);
        }
        else
        {
            var interval = input == "logical"
                ? (DataValue)new DvInterval<DvQuantity> { Lower = lower, Upper = upper, LowerIncluded = true }
                : storage;
            builder.SetValue(reading, Parse(rangePath), interval);
            builder.SetValue(reading, Parse($"{quantityPath}/magnitude"), 100d);
            builder.SetValue(reading, Parse($"{quantityPath}/units"), "mm[Hg]");
        }

        if (input == "wrong-bound")
        {
            FailsAt(builder, $"{OriginalEvent}/{rangePath}/lower");
        }
        else
        {
            var result = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{rangePath}")).ShouldHaveSingleItem()
                .Node.ShouldBeOfType<DvInterval<DvOrdered>>();
            result.LowerIncluded.ShouldBeTrue();
            result.Lower.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(80d);
            result.Upper.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120d);
            result.Lower.ShouldNotBeSameAs(lower);
        }
    }

    [Fact]
    public void GivenOverlappingKeyedBindings_WhenBuildingPinnedPressures_ThenEachReadingUsesItsOwnEvent()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        SetOrigin(builder, PinnedObservation);
        var first = new OccurrenceKey("first");
        var second = new OccurrenceKey("second");
        foreach (var (key, time, systolic, diastolic) in new[]
        {
            (first, "2026-01-01T09:01:00Z", 120d, 80d),
            (second, "2026-01-01T09:02:00Z", 135d, 84d),
        })
        {
            var pressure = builder.Bind(Parse($"{PinnedEvent}/{Systolic}"), key);
            builder.SetValue(pressure, Parse("value"), Quantity(systolic), "POINT_EVENT");
            var reading = builder.Bind(Parse(PinnedEvent), key);
            builder.SetValue(reading, Parse("time"), Time(time));
            builder.SetValue(builder.Bind(Parse($"{PinnedEvent}/{Diastolic}"), key), Parse("value"), Quantity(diastolic));
        }

        var composition = Successful(builder);

        var events = PathReader.Select(composition, Parse(PinnedEvent));
        events.Select(e => e.RmTypeName).ShouldBe(["POINT_EVENT<ITEM_STRUCTURE>", "POINT_EVENT<ITEM_STRUCTURE>"]);
        events.Select(e => ((PointEvent<ItemStructure>)e.Node).Time!.Value).ShouldBe(
            ["2026-01-01T09:01:00Z", "2026-01-01T09:02:00Z"]);
        ReadQuantities(composition, Systolic).ShouldBe([120d, 135d]);
        ReadQuantities(composition, Diastolic).ShouldBe([80d, 84d]);
        var observation = PathReader.Select(composition, Parse(PinnedObservation)).ShouldHaveSingleItem().Node.ShouldBeOfType<Observation>();
        observation.Data!.Origin!.Value.ShouldBe("2026-01-01T09:00:00Z");
        observation.Encoding!.CodeString.ShouldBe("UTF-8");
        composition.ArchetypeDetails!.RmVersion.ShouldBe("1.1.0");
        observation.ArchetypeDetails!.RmVersion.ShouldBe("1.1.0");
    }

    [Fact]
    public void GivenPinnedEvent_WhenWritingPosition_ThenTheForbiddenNodeIsReported()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        builder.SetValue(builder.Bind(Parse(PinnedEvent)), Parse(Position), new DvText { Value = "Sitting" }, "POINT_EVENT");

        FailsAt(builder, $"{PinnedEvent}/{Position}");
    }

    [Fact]
    public void GivenOriginalFixture_WhenWritingPosition_ThenTheScopedTypedValueCanBeRead()
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse(Position), new DvText { Value = "Sitting" });
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));

        var composition = Successful(builder);

        var result = PathReader.Select(composition, Parse($"{OriginalEvent}/{Position}")).ShouldHaveSingleItem();
        result.Node.ShouldBeOfType<DvText>().Value.ShouldBe("Sitting");
        PathReader.Select(composition, Parse($"{OriginalEvent}/state/items[at0008,'Body position'][1]"))
            .ShouldHaveSingleItem().Node.ShouldBeOfType<Element>().Name!.Value.ShouldBe("Body position");
    }

    [Theory]
    [InlineData("..", OriginalEvent + "/..")]
    [InlineData("/context/start_time", "/context/start_time")]
    [InlineData("data/unknown", OriginalEvent + "/data/unknown")]
    [InlineData("data/items[at9999]/value", OriginalEvent + "/data/items[at9999]/value")]
    [InlineData("data/items[at0004]/value/precision", OriginalEvent + "/data/items[at0004]/value/precision")]
    [InlineData("data/items[at0004]/name", OriginalEvent + "/data/items[at0004]/name")]
    public void GivenScopedHandle_WhenWritingOutsideItsPermittedTemplateShape_ThenBuildFails(string relative, string issuePath)
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse(relative), 1);

        FailsAt(builder, issuePath);
    }

    [Fact]
    public void GivenForeignHandle_WhenWriting_ThenNoCompositionIsReturned()
    {
        var other = OriginalReading(out var reading);
        other.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
        var builder = new CompositionBuilder(Original, Context(Original));
        builder.SetValue(reading, Parse(Position), new DvText { Value = "Sitting" });

        FailsAt(builder, $"{OriginalEvent}/{Position}");
        Successful(other);
    }

    [Theory]
    [InlineData(OriginalObservation + "/data[at9999]")]
    [InlineData("content")]
    [InlineData("/../content")]
    public void GivenInvalidBindPath_WhenFinalizing_ThenBuildFailsAtTheBinding(string path)
    {
        var builder = new CompositionBuilder(Original, Context(Original));
        builder.Bind(Parse(path));

        FailsAt(builder, path);
    }

    [Fact]
    public void GivenNoCallerMetadata_WhenBindingAnEvent_ThenOriginTimeAndEncodingAreNotInvented()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned) with { DefaultEncoding = null });
        builder.SetValue(builder.Bind(Parse(PinnedEvent)), Parse($"{Systolic}/value"), Quantity(120), "POINT_EVENT");

        var result = builder.Finalize();

        result.Composition.ShouldBeNull();
        result.Issues.Select(i => i.Path).ShouldContain(PinnedObservation + "/encoding");
        result.Issues.Select(i => i.Path).ShouldContain(PinnedObservation + History + "/origin");
        result.Issues.Select(i => i.Path).ShouldContain(PinnedEvent + "/time");
    }

    [Fact]
    public void GivenExplicitEncodingAndNoDefault_WhenBuilding_ThenTheCallerSuppliedEncodingIsUsed()
    {
        var builder = new CompositionBuilder(Original, Context(Original) with { DefaultEncoding = null });
        var entry = builder.Bind(Parse(OriginalObservation));
        builder.SetValue(entry, Parse("encoding"), Code("IANA_character-sets", "ISO-8859-1"));
        SetOrigin(builder, OriginalObservation);
        builder.SetValue(builder.Bind(Parse(OriginalEvent)), Parse("time"), Time("2026-01-01T09:01:00Z"));
        builder.SetValue(builder.Bind(Parse(OriginalEvent)), Parse($"{Systolic}/value"), Quantity(120));

        var composition = Successful(builder);

        composition.Content!.ShouldHaveSingleItem().ShouldBeOfType<Observation>().Encoding!.CodeString.ShouldBe("ISO-8859-1");
    }

    [Theory]
    [InlineData("language", "/language")]
    [InlineData("template", "/archetype_details/template_id")]
    [InlineData("setting", "/context/setting")]
    public void GivenInvalidConstructionContext_WhenFinalizing_ThenTheSourcePathIsReported(string invalid, string expected)
    {
        var context = Context(Original);
        context = invalid switch
        {
            "language" => context with { Language = null },
            "template" => context with { TemplateId = "foreign" },
            _ => context with { Setting = null },
        };

        FailsAt(new CompositionBuilder(Original, context), expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAStagedQuantity_WhenFinalizing_ThenZeroMustHaveBeenWrittenExplicitly(bool writeZero)
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse($"{Systolic}/value/units"), "mm[Hg]");
        if (writeZero)
        {
            builder.SetValue(reading, Parse($"{Systolic}/value/magnitude"), 0d);
            var result = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{Systolic}/value")).ShouldHaveSingleItem();
            result.Node.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(0d);
        }
        else
        {
            FailsAt(builder, $"{OriginalEvent}/{Systolic}/value/magnitude");
        }
    }

    [Fact]
    public void GivenWholeValue_WhenALaterWriteOverlaps_ThenTheCallerInstanceIsUnchanged()
    {
        var builder = OriginalReading(out var reading);
        var quantity = Quantity(120);
        builder.SetValue(reading, Parse($"{Systolic}/value"), quantity);
        builder.SetValue(reading, Parse($"{Systolic}/value/magnitude"), 135d);

        FailsAt(builder, $"{OriginalEvent}/{Systolic}/value/magnitude");
        quantity.Magnitude.ShouldBe(120d);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DV_QUANTITY")]
    public void GivenAbstractEvent_WhenHintDoesNotResolveIt_ThenTheValueDoesNotChooseItsType(string? hint)
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        builder.SetValue(builder.Bind(Parse(PinnedEvent)), Parse($"{Systolic}/value"), Quantity(120), hint);

        FailsAt(builder, PinnedEvent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DV_QUANTITY")]
    public void GivenTwoConcreteValueAlternatives_WhenWriting_ThenAnExplicitUniqueHintIsRequired(string? hint)
    {
        var template = WithValueAlternative("DV_TEXT");
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(55), hint);

        if (hint is null)
        {
            FailsAt(builder, $"{OriginalEvent}/{Systolic}/value");
        }
        else
        {
            PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{Systolic}/value"))
                .ShouldHaveSingleItem().Node.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(55d);
        }
    }

    [Fact]
    public void GivenIndistinguishableTemplateAlternatives_WhenHintMatchesBoth_ThenNeitherConstraintIsChosen()
    {
        var builder = OriginalReading(out var reading, WithValueAlternative("DV_QUANTITY"));
        builder.SetValue(reading, Parse($"{Systolic}/value/magnitude"), 55d, "DV_QUANTITY");

        FailsAt(builder, $"{OriginalEvent}/{Systolic}/value");
    }

    [Fact]
    public void GivenConcreteAlternatives_WhenHintSelectsText_ThenQuantityAttributesCannotBeUsed()
    {
        var builder = OriginalReading(out var reading, WithValueAlternative("DV_TEXT"));
        builder.SetValue(reading, Parse($"{Systolic}/value/magnitude"), 55d, "DV_TEXT");

        FailsAt(builder, $"{OriginalEvent}/{Systolic}/value/magnitude");
    }

    [Fact]
    public void GivenTwoPendingChoices_WhenSeparateAssignmentsHintEachChoice_ThenBothResolve()
    {
        var template = WithValueAlternative("DV_TEXT", eventType: "EVENT");
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, OriginalObservation);
        var reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(55), "DV_QUANTITY");
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");

        var composition = Successful(builder);

        PathReader.Select(composition, Parse(OriginalEvent)).ShouldHaveSingleItem().Node.ShouldBeOfType<PointEvent<ItemStructure>>();
        PathReader.Select(composition, Parse($"{OriginalEvent}/{Systolic}/value"))
            .ShouldHaveSingleItem().Node.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(55d);
    }

    [Fact]
    public void GivenCovariantEventHint_WhenBuilding_ThenTheLogicalChoiceUsesItsStorableClosure()
    {
        var template = ModifyOriginal((document, ns) =>
            document.Descendants(ns + "rm_type_name").Single(node => node.Value == "POINT_EVENT").Value = "EVENT<ITEM_STRUCTURE>");
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, OriginalObservation);
        var reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT<ITEM_TREE>");
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(55));

        var result = PathReader.Select(Successful(builder), Parse(OriginalEvent)).ShouldHaveSingleItem();

        result.Node.ShouldBeOfType<PointEvent<ItemStructure>>().Data.ShouldBeOfType<ItemTree>();
    }

    [Fact]
    public void GivenAnAlreadySelectedEvent_WhenAConflictingHintArrives_ThenTheEventCannotChangeTypes()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        var reading = builder.Bind(Parse(PinnedEvent));
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120), "POINT_EVENT");
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "INTERVAL_EVENT");

        FailsAt(builder, PinnedEvent + "/time");
    }

    [Fact]
    public void GivenAWholeStructuralObject_WhenWritingIt_ThenItsUnplannedSubtreeIsRejected()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        builder.SetValue(builder.Bind(Parse("/")), Parse("context"), new EventContext { Location = "unconstrained" });

        FailsAt(builder, "/context");
    }

    [Fact]
    public void GivenNestedRepeatKeys_WhenBuilding_ThenTheSameChildKeyDoesNotAliasAcrossParents()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        foreach (var (key, pressure) in new[] { ("left", 110d), ("right", 125d) })
        {
            var observationKey = new OccurrenceKey(key);
            var observation = builder.Bind(Parse(PinnedObservation + History), observationKey);
            builder.SetValue(observation, Parse("origin"), Time("2026-01-01T09:00:00Z"));
            var reading = builder.Bind(Parse(PinnedEvent), new OccurrenceKey("reading", observationKey));
            builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
            builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(pressure));
        }

        var composition = Successful(builder);

        var observations = PathReader.Select(composition, Parse(PinnedObservation));
        observations.Count.ShouldBe(2);
        ReadQuantities(composition, Systolic).ShouldBe([110d, 125d]);
        foreach (var observation in observations)
        {
            PathReader.Select(observation, Parse("data/events")).ShouldHaveSingleItem();
        }
    }

    [Fact]
    public void GivenKeyedEvents_WhenWritingByNameAndPosition_ThenOnlyTheSelectedEventIsUpdated()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        SetOrigin(builder, PinnedObservation);
        foreach (var (key, pressure) in new[] { ("first", 120d), ("second", 135d) })
        {
            var reading = builder.Bind(Parse(PinnedEvent), new OccurrenceKey(key));
            builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
            builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(pressure));
        }

        var second = builder.Bind(Parse(PinnedEvent + "[2]"));
        builder.SetValue(second, Parse("data/items[at0004,'Systolic'][1]/value"), Quantity(145));

        ReadQuantities(Successful(builder), Systolic).ShouldBe([120d, 145d]);
    }

    [Fact]
    public void GivenASingleAttribute_WhenSelectingItsFirstPosition_ThenItMatchesLikePathReader()
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse("data[at0003][1]/items[at0004]/value"), Quantity(120));

        var result = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/data[at0003][1]/items[at0004]/value"));

        result.ShouldHaveSingleItem().Node.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120d);
    }

    [Fact]
    public void GivenAnUnfilledArchetypeSlot_WhenBinding_ThenItCannotBeBuiltAsAnOrdinaryNode()
    {
        const string slotPath = "state[at0007]/items[at0008]";
        var template = ModifyOriginal((document, ns) =>
        {
            var slot = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "node_id") == "at0008");
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            slot.SetAttributeValue(xsi + "type", "ARCHETYPE_SLOT");
            slot.Element(ns + "attributes")!.Remove();
        });
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
        builder.Bind(Parse($"{OriginalEvent}/{slotPath}"));

        FailsAt(builder, $"{OriginalEvent}/{slotPath}");
    }

    [Fact]
    public void GivenInternalReference_WhenBuildingIt_ThenTheUseSiteSuppliesIdentityAndTheTargetSuppliesChildren()
    {
        const string useSite = "data[at0003]/items[at0009]";
        var template = ModifyOriginal((document, ns) =>
        {
            var item = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "node_id") == "at0004");
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            item.AddAfterSelf(new XElement(ns + "children",
                new XAttribute(xsi + "type", "ARCHETYPE_INTERNAL_REF"),
                new XElement(ns + "rm_type_name", "ELEMENT"),
                new XElement(item.Element(ns + "occurrences")!),
                new XElement(ns + "node_id", "at0009"),
                new XElement(ns + "target_path", "/data[at0001]/events[at0002]/state[at0007]/items[at0008]")));
            item.Parent!.Element(ns + "cardinality")!.Element(ns + "interval")!.Element(ns + "upper")!.Value = "2";
            var term = document.Descendants(ns + "term_definitions").Single(node => (string?)node.Attribute("code") == "at0008");
            term.AddAfterSelf(new XElement(ns + "term_definitions", new XAttribute("code", "at0009"),
                new XElement(ns + "items", new XAttribute("id", "text"), "Position reference")));
        });
        var builder = OriginalReading(out var reading, template);
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
        builder.SetValue(reading, Parse(useSite + "/value"), new DvText { Value = "Sitting" });

        var position = PathReader.Select(Successful(builder), Parse($"{OriginalEvent}/{useSite}")).ShouldHaveSingleItem()
            .Node.ShouldBeOfType<Element>();

        position.ArchetypeNodeId.ShouldBe("at0009");
        position.Name!.Value.ShouldBe("Position reference");
        position.Value.ShouldBeOfType<DvText>().Value.ShouldBe("Sitting");
    }

    [Fact]
    public void GivenAnEarlierDeferredWrite_WhenALaterWriteResolvesTheChoice_ThenCallOrderDeterminesTheValue()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        SetOrigin(builder, PinnedObservation);
        var eventHandle = builder.Bind(Parse(PinnedEvent));
        builder.SetValue(eventHandle, Parse($"{Systolic}/value"), Quantity(120));
        builder.SetValue(eventHandle, Parse($"{Systolic}/value"), Quantity(135), "POINT_EVENT");
        builder.SetValue(eventHandle, Parse("time"), Time("2026-01-01T09:01:00Z"));

        ReadQuantities(Successful(builder), Systolic).ShouldBe([135d]);
    }

    [Fact]
    public void GivenCallerOwnedValues_WhenFinalizingTwice_ThenOutputsShareNoMutableInput()
    {
        var builder = OriginalReading(out var reading);
        var input = Quantity(120);
        builder.SetValue(reading, Parse($"{Systolic}/value"), input);
        var first = Successful(builder);
        var firstPressure = PathReader.Select(first, Parse($"{OriginalEvent}/{Systolic}/value")).ShouldHaveSingleItem().Node.ShouldBeOfType<DvQuantity>();
        firstPressure.Magnitude = 160;
        first.Language!.CodeString = "changed";

        var second = Successful(builder);

        input.Magnitude.ShouldBe(120d);
        second.Language!.CodeString.ShouldBe("en");
        PathReader.Select(second, Parse($"{OriginalEvent}/{Systolic}/value"))
            .ShouldHaveSingleItem().Node.ShouldBeOfType<DvQuantity>().Magnitude.ShouldBe(120d);
    }

    [Fact]
    public void GivenAContextFacility_WhenFinalizing_ThenEachCompositionGetsItsOwnCopy()
    {
        var facility = new PartyIdentified
        {
            Name = "Central Laboratory",
            Identifiers = [new DvIdentifier { Id = "LAB-7" }],
        };
        var builder = new CompositionBuilder(Original, Context(Original) with { HealthCareFacility = facility });
        SetOrigin(builder, OriginalObservation);
        var reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"));
        builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));

        var first = Successful(builder).Context!.HealthCareFacility.ShouldNotBeNull();
        first.Name.ShouldBe("Central Laboratory");
        var identifier = first.Identifiers.ShouldNotBeNull().ShouldHaveSingleItem();
        identifier.Id.ShouldBe("LAB-7");
        identifier.Id = "changed";

        facility.Identifiers.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe("LAB-7");
        Successful(builder).Context!.HealthCareFacility.ShouldNotBeNull()
            .Identifiers.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe("LAB-7");
    }

    [Fact]
    public void GivenPinnedBloodPressureWithoutPrecision_WhenValidatingBuilderResult_ThenBothQuantitiesPass()
    {
        var builder = PinnedReading(out var reading);
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse(Diastolic + "/value"), Quantity(80));
        var composition = Successful(builder);

        foreach (var relativePath in new[] { Systolic, Diastolic })
        {
            var path = $"{PinnedEvent}/{relativePath}/value";
            PathReader.Select(composition, Parse(path)).ShouldHaveSingleItem().Node
                .ShouldBeOfType<DvQuantity>().Precision.ShouldBeNull();
            ValidationPaths(composition, Pinned).ShouldNotContain(path);
        }
    }

    [Fact]
    public void GivenForbiddenSystolicUnits_WhenValidatingBuilderResult_ThenTheQuantityPathIsReported()
    {
        var builder = PinnedReading(out var reading);
        builder.SetValue(reading, Parse(Systolic + "/value"), new DvQuantity { Magnitude = 120, Units = "kg", Precision = 0 });

        var composition = Successful(builder);
        ValidationPaths(composition, Pinned).ShouldContain($"{PinnedEvent}/{Systolic}/value");
    }

    [Fact]
    public void GivenInterleavedNodeIds_WhenValidating_ThenTheIssuePathReselectsTheBadSameIdSibling()
    {
        var builder = PinnedReading(out var reading);
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse(Diastolic + "/value"), Quantity(80));
        var composition = Successful(builder);
        var data = PathReader.Select(composition, Parse(PinnedEvent + "/data[at0003]"))
            .ShouldHaveSingleItem().Node.ShouldBeOfType<ItemTree>();
        data.Items!.Select(item => item.ArchetypeNodeId).ShouldBe(["at0004", "at0005"]);
        var bad = new DvQuantity { Magnitude = 120, Units = "kg" };
        data.Items!.Add(new Element { ArchetypeNodeId = "at0004", Name = new DvText { Value = "Systolic" }, Value = bad });

        var issue = TemplateValidator.Validate(composition, Pinned)
            .Where(issue => issue.Code == "quantity").ShouldHaveSingleItem();

        issue.Path.ShouldBe(PinnedEvent + "/data[at0003]/items[at0004][2]/value");
        PathReader.Select(composition, Parse(issue.Path)).ShouldHaveSingleItem().Node.ShouldBeSameAs(bad);
    }

    [Fact]
    public void GivenNullBeforeIdlessMember_WhenValidating_ThenTheIssuePathReselectsTheMember()
    {
        var builder = PinnedReading(out var reading);
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse(Diastolic + "/value"), Quantity(80));
        var composition = Successful(builder);
        var path = PinnedEvent + "/data[at0003]/items";
        var data = PathReader.Select(composition, Parse(PinnedEvent + "/data[at0003]"))
            .ShouldHaveSingleItem().Node.ShouldBeOfType<ItemTree>();
        var bad = new Cluster();
        data.Items!.Add(null!);
        data.Items!.Add(bad);

        var issue = TemplateValidator.Validate(composition, Pinned).Where(issue => issue.Code == "rm-type")
            .ShouldHaveSingleItem();
        issue.Path.ShouldBe(path + "[3]");
        PathReader.Select(composition, Parse(issue.Path)).ShouldHaveSingleItem().Node.ShouldBeSameAs(bad);
    }

    [Fact]
    public void GivenPinnedPulseDeviceWithoutTheMaskingSlot_WhenValidating_ThenAt1013AdmitsTheDevice()
    {
        const string deviceId = "openEHR-EHR-CLUSTER.device.v1";
        var template = ModifyFixture(PinnedFixture, (document, ns) =>
        {
            var deviceSlot = document.Descendants(ns + "children")
                .Single(node => (string?)node.Element(ns + "node_id") == "at1013");
            deviceSlot.ElementsAfterSelf(ns + "children")
                .Single(node => (string?)node.Element(ns + "node_id") == "at1056").Remove();
        });
        var composition = Successful(BuildPulseRate(template, PinnedPulseRate + "[name/value='Pulse Rate']"));
        var pulse = PathReader.Select(composition, Parse(PinnedPulse)).ShouldHaveSingleItem().Node.ShouldBeOfType<Observation>();
        pulse.Protocol = new ItemTree
        {
            ArchetypeNodeId = "at0010",
            Items = [new Cluster
            {
                ArchetypeNodeId = deviceId,
                ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = deviceId }, RmVersion = "1.1.0" },
            }],
        };

        TemplateValidator.Validate(composition, template).ShouldBeEmpty();
    }

    [Fact]
    public void GivenForbiddenCategory_WhenValidatingBuilderResult_ThenTheDefiningCodePathIsReported()
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned) with { Category = Coded("431", "persistent") });

        var composition = Successful(builder);
        ValidationPaths(composition, Pinned).ShouldContain("/category/defining_code");
    }

    [Fact]
    public void GivenMissingRequiredObservation_WhenValidatingBuilderResult_ThenContentIsReported()
    {
        var composition = Successful(new CompositionBuilder(Original, Context(Original)));

        ValidationPaths(composition, Original).ShouldContain("/content");
    }

    [Fact]
    public void GivenValidPressureAndPosition_WhenValidatingBuilderResult_ThenThereAreNoIssues()
    {
        var builder = OriginalReading(out var reading);
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse(Position), new DvText { Value = "Standing" });

        ValidationPaths(Successful(builder), Original).ShouldBeEmpty();
    }

    [Fact]
    public void GivenBuilderStoresAQuantityIntervalInTheWiderRmClosure_WhenValidating_ThenItsBoundTypesDetermineConformance()
    {
        var template = WithQuantityInterval();
        var builder = OriginalReading(out var reading, template);
        var input = Quantity(100);
        input.NormalRange = new DvInterval<DvOrdered> { Lower = Quantity(80), Upper = Quantity(120) };
        builder.SetValue(reading, Parse(Systolic + "/value"), input);
        var composition = Successful(builder);
        var path = $"{OriginalEvent}/{Systolic}/value/normal_range";
        var interval = PathReader.Select(composition, Parse(path)).ShouldHaveSingleItem().Node.ShouldBeOfType<DvInterval<DvOrdered>>();

        ValidationPaths(composition, template).ShouldBeEmpty();
        interval.Lower = new DvCount { Magnitude = 80 };
        ValidationPaths(composition, template).ShouldContain(path);
    }

    [Fact]
    public void GivenMalformedNamedTemporalValue_WhenValidatingBuilderResult_ThenTheLexicalPathIsReported()
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var @event = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "POINT_EVENT");
            var time = @event.Elements(ns + "attributes")
                .Single(attribute => (string?)attribute.Element(ns + "rm_attribute_name") == "time").Element(ns + "children")!;
            time.Add(Member(ns, "value", 1, ConstraintObject(ns, "C_COMPLEX_OBJECT", "ISO8601_DATE_TIME")));
        });
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, OriginalObservation);
        var reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));
        builder.SetValue(reading, Parse("time/value"), "not-a-time");

        var composition = Successful(builder);
        ValidationPaths(composition, template).ShouldContain(OriginalEvent + "/time/value");
    }

    [Theory]
    [InlineData("Pressure by cuff", true)]
    [InlineData("Pressure by wrist", false)]
    public void GivenCodedNamePattern_WhenValidatingBuilderResult_ThenTheLabelMustMatch(string label, bool valid)
    {
        var template = ModifyOriginal((document, ns) =>
        {
            var observation = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "OBSERVATION");
            var name = NameMember(ns, "DV_CODED_TEXT", label);
            name.Descendants(ns + "item").Single().Add(new XElement(ns + "pattern", "Pressure by cuff"));
            var code = ConstraintObject(ns, "C_CODE_PHRASE", "CODE_PHRASE");
            code.Add(new XElement(ns + "terminology_id", new XElement(ns + "value", "local")), new XElement(ns + "code_list", "at0042"));
            name.Element(ns + "children")!.Add(Member(ns, "defining_code", 1, code));
            observation.Add(name);
        });
        var path = $"{OriginalObservation}[name/value='{label}']";
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, path);
        var reading = builder.Bind(Parse(path + History + "/events[at0002]"));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"));
        builder.SetValue(reading, Parse(Systolic + "/value"), Quantity(120));

        var issues = ValidationPaths(Successful(builder), template);
        if (valid)
        {
            issues.ShouldBeEmpty();
        }
        else
        {
            issues.ShouldContain(OriginalObservation + "/name/value");
        }
    }

    private static IEnumerable<string> ValidationPaths(Composition composition, OperationalTemplate template) =>
        TemplateValidator.Validate(composition, template).Select(issue => issue.Path);

    private static CompositionBuilder PinnedReading(out OccurrenceHandle reading)
    {
        var builder = new CompositionBuilder(Pinned, Context(Pinned));
        SetOrigin(builder, PinnedObservation);
        reading = builder.Bind(Parse(PinnedEvent));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"), "POINT_EVENT");
        return builder;
    }

    private static CompositionBuilder OriginalReading(out OccurrenceHandle reading, OperationalTemplate? template = null)
    {
        template ??= Original;
        var builder = new CompositionBuilder(template, Context(template));
        SetOrigin(builder, OriginalObservation);
        reading = builder.Bind(Parse(OriginalEvent));
        builder.SetValue(reading, Parse("time"), Time("2026-01-01T09:01:00Z"));
        return builder;
    }

    private static void SetOrigin(CompositionBuilder builder, string observation) =>
        builder.SetValue(builder.Bind(Parse(observation + History)), Parse("origin"), Time("2026-01-01T09:00:00Z"));

    private static IEnumerable<double> ReadQuantities(Composition composition, string pressure) =>
        PathReader.Select(composition, Parse($"{PinnedEvent}/{pressure}/value")).Select(r => r.Node.ShouldBeOfType<DvQuantity>().Magnitude);

    private static Composition Successful(CompositionBuilder builder)
    {
        var result = builder.Finalize();
        result.Issues.ShouldBeEmpty(string.Join(Environment.NewLine, result.Issues.Select(i => $"{i.Path}: {i.Message}")));
        return result.Composition.ShouldNotBeNull();
    }

    private static void FailsAt(CompositionBuilder builder, string path)
    {
        var result = builder.Finalize();
        result.Composition.ShouldBeNull();
        result.Issues.Select(i => i.Path).ShouldContain(path);
        result.Issues.ShouldAllBe(i => !string.IsNullOrWhiteSpace(i.Path));
    }

    private static ConstructionContext Context(OperationalTemplate template) => new(
        new PartyIdentified { Name = "Recorder" },
        new PartySelf(),
        Code("ISO_639-1", "en"),
        Code("ISO_3166-1", "NZ"),
        Coded("433", "event"),
        Time("2026-01-01T08:55:00Z"),
        Coded("238", "other care"),
        template.TemplateId)
    {
        DefaultEncoding = Code("IANA_character-sets", "UTF-8"),
    };

    private static ArchetypePath Parse(string path) => ArchetypePath.Parse(path).Path.ShouldNotBeNull();

    private static void WriteSystolic(CompositionBuilder builder, OccurrenceHandle reading, bool wholeValue)
    {
        if (wholeValue)
        {
            builder.SetValue(reading, Parse($"{Systolic}/value"), Quantity(120));
            return;
        }

        builder.SetValue(reading, Parse($"{Systolic}/value/magnitude"), 120d);
        builder.SetValue(reading, Parse($"{Systolic}/value/units"), "mm[Hg]");
    }

    private static XElement SystolicElement(XDocument document, XNamespace ns) =>
        document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "node_id") == "at0004");

    private static DvQuantity Quantity(double magnitude) => new() { Magnitude = magnitude, Units = "mm[Hg]" };

    private static DvDateTime Time(string value) => new() { Value = value };

    private static DvCodedText Coded(string code, string value) => new() { Value = value, DefiningCode = Code("openehr", code) };

    private static CodePhrase Code(string system, string code) => new()
    {
        CodeString = code,
        TerminologyId = new TerminologyId { Value = system },
    };

    private static OperationalTemplate Load(params string[] path)
    {
        using var stream = File.OpenRead(Path.Combine([AppContext.BaseDirectory, .. path]));
        return OperationalTemplateParser.Parse(stream);
    }

    private static OperationalTemplate WithValueAlternative(string type, string? eventType = null) =>
        ModifyOriginal((document, ns) =>
        {
            var quantity = document.Descendants(ns + "children")
                .Single(node => (string?)node.Element(ns + "rm_type_name") == "DV_QUANTITY");
            var other = new XElement(quantity);
            other.Element(ns + "rm_type_name")!.Value = type;
            quantity.AddAfterSelf(other);
            if (eventType is not null)
            {
                document.Descendants(ns + "rm_type_name").Single(node => node.Value == "POINT_EVENT").Value = eventType;
            }
        });

    private static OperationalTemplate ModifyOriginal(Action<XDocument, XNamespace> modify) =>
        ModifyFixture(["TestData", "BloodPressurePosition.opt"], modify);

    private static OperationalTemplate WithQuantityInterval() => ModifyOriginal((document, ns) =>
    {
        var quantity = document.Descendants(ns + "children").Single(node => (string?)node.Element(ns + "rm_type_name") == "DV_QUANTITY");
        var bounds = new XElement(quantity);
        var interval = new XElement(quantity);
        interval.Element(ns + "rm_type_name")!.Value = "DV_INTERVAL<DV_QUANTITY>";
        interval.Add(Member(ns, "lower", 1, bounds), Member(ns, "upper", 1, new XElement(bounds)));
        quantity.Add(Member(ns, "normal_range", 1, interval));
    });

    private static OperationalTemplate ModifyFixture(string[] path, Action<XDocument, XNamespace> modify)
    {
        var document = XDocument.Load(Path.Combine([AppContext.BaseDirectory, .. path]));
        XNamespace ns = "http://schemas.openehr.org/v1";
        modify(document, ns);
        using var stream = new MemoryStream();
        document.Save(stream);
        stream.Position = 0;
        return OperationalTemplateParser.Parse(stream);
    }

    private static XElement Member(XNamespace ns, string name, int upper, params XElement[] children)
    {
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        return new XElement(ns + "attributes",
            new XAttribute(xsi + "type", "C_SINGLE_ATTRIBUTE"),
            new XElement(ns + "rm_attribute_name", name),
            new XElement(ns + "existence",
                new XElement(ns + "lower_unbounded", false),
                new XElement(ns + "upper_unbounded", false),
                new XElement(ns + "lower", 0),
                new XElement(ns + "upper", upper)), children);
    }

    // Original MIT test constraints; the pinned OPT is only modified in memory.
    private static XElement ConstraintObject(XNamespace ns, string kind, string type)
    {
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        return new XElement(ns + "children", new XAttribute(xsi + "type", kind),
            new XElement(ns + "rm_type_name", type),
            new XElement(ns + "occurrences", new XElement(ns + "lower_unbounded", false),
                new XElement(ns + "upper_unbounded", false), new XElement(ns + "lower", 1), new XElement(ns + "upper", 1)),
            new XElement(ns + "node_id"));
    }

    private static XElement NameMember(XNamespace ns, string type, params string[] names)
    {
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        var text = ConstraintObject(ns, "C_PRIMITIVE_OBJECT", "STRING");
        text.Add(new XElement(ns + "item", new XAttribute(xsi + "type", "C_STRING"),
            names.Select(name => new XElement(ns + "list", name))));
        var name = ConstraintObject(ns, "C_COMPLEX_OBJECT", type);
        name.Add(Member(ns, "value", 1, text));
        return Member(ns, "name", 1, name);
    }
}
