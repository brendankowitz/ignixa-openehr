// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Which undeclared members a projection may drop (coordinator ruling on review finding C1): a member whose loss would
/// change what the value asserts (a qualifier of an ordered or quantified value, an interval bound, multimedia content)
/// refuses the whole value at that member, Unmapped and with nothing staged or reported as dropped; a member whose loss
/// only makes the value less specific is dropped as Lossy.
/// </summary>
public class OpenEhrProjectionPolicyTests
{
    private const string AssertionChanged = "the template does not declare this member of the value, and dropping it would change what the value asserts, so the value is not mapped";

    [Fact]
    public void GivenAnUndeclaredAccuracy_WhenProjected_ThenTheValueIsRefusedAtTheAccuracy()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var quantity = new DvQuantity { Magnitude = 5, Units = "mm[Hg]", UnitsSystem = "http://unitsofmeasure.org", Accuracy = 0.5d };

        Stage(fixture, ProjectionTemplate.Listed + "/value", quantity).ShouldBeFalse();

        ShouldBeRefusedAt(fixture, ProjectionTemplate.Listed + "/value/accuracy");
    }

    [Theory]
    [InlineData("normal_status")]
    [InlineData("normal_range")]
    [InlineData("accuracy_is_percent")]
    public void GivenAnotherUndeclaredQualifier_WhenProjected_ThenTheValueIsRefusedAtIt(string member)
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var quantity = new DvQuantity { Magnitude = 5, Units = "mm[Hg]" };
        switch (member)
        {
            case "normal_status":
                quantity.NormalStatus = Code("openehr_normal_statuses", "H");
                break;
            case "normal_range":
                quantity.NormalRange = new DvInterval<DvOrdered> { Lower = Quantity(1), Upper = Quantity(9), LowerIncluded = true, UpperIncluded = true };
                break;
            default:
                quantity.AccuracyIsPercent = true;
                break;
        }

        Stage(fixture, ProjectionTemplate.Listed + "/value", quantity).ShouldBeFalse();

        ShouldBeRefusedAt(fixture, ProjectionTemplate.Listed + "/value/" + member);
    }

    [Fact]
    public void GivenMultimediaByReference_WhenItsUriIsUndeclared_ThenTheValueIsRefusedAtTheUriWhileItsAlternateTextWouldBeDropped()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var media = new DvMultimedia { MediaType = Code("IANA_media-types", "text/plain"), Size = 3, AlternateText = "note", Uri = new DvUri { Value = "https://example.org/n" } };

        Stage(fixture, ProjectionTemplate.Media + "/value", media).ShouldBeFalse();

        ShouldBeRefusedAt(fixture, ProjectionTemplate.Media + "/value/uri");
    }

    [Fact]
    public void GivenADeclaredComparator_WhenProjected_ThenItIsKeptWithoutAnIssue()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var scope = StageEvent(fixture);

        Stage(fixture, ProjectionTemplate.Compared + "/value", new DvQuantity { Magnitude = 5, Units = "mm[Hg]", MagnitudeStatus = "<" }, scope).ShouldBeTrue();

        var built = Select(fixture.Build(Context() with { TemplateId = ProjectionTemplate.TemplateId }), ProjectionTemplate.Compared + "/value").ShouldHaveSingleItem().ShouldBeOfType<DvQuantity>();
        (built.Magnitude, built.MagnitudeStatus).ShouldBe((5d, "<"));
        fixture.Diagnostics.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAConcreteIntervalWhoseBoundsTheTemplateDoesNotDeclare_WhenProjected_ThenTheValueIsRefusedAtItsFirstBound()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var range = new DvInterval<DvQuantity> { Lower = Quantity(1), Upper = Quantity(5), LowerIncluded = true, UpperIncluded = true };

        Stage(fixture, ProjectionTemplate.Range + "/value", range).ShouldBeFalse();

        ShouldBeRefusedAt(fixture, ProjectionTemplate.Range + "/value/lower");
    }

    [Fact]
    public void GivenADeclaredBoundWithAnUndeclaredComparator_WhenProjected_ThenTheSamePolicyRefusesItInsideTheBound()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var range = new DvInterval<DvQuantity>
        {
            Lower = new DvQuantity { Magnitude = 1, Units = "mm[Hg]", MagnitudeStatus = ">=" },
            Upper = Quantity(5),
            LowerIncluded = true,
            UpperIncluded = true,
        };

        Stage(fixture, ProjectionTemplate.BoundedRange + "/value", range).ShouldBeFalse();

        ShouldBeRefusedAt(fixture, ProjectionTemplate.BoundedRange + "/value/lower/magnitude_status");
    }

    [Fact]
    public void GivenAnIdentifiersIssuerTypeAndAssigner_WhenUndeclared_ThenEachIsDroppedAsLossyAndTheIdIsKept()
    {
        var fixture = new PlanFixture(ProjectionTemplate.Template);
        var identifier = new DvIdentifier { Id = "123", Issuer = "SECRET-issuer", Type = "MR", Assigner = "SECRET-assigner" };

        Stage(fixture, ProjectionTemplate.Identifier + "/value", identifier, StageEvent(fixture)).ShouldBeTrue();
        fixture.Diagnostics.Issues.ShouldBeEmpty();

        Select(fixture.Build(Context() with { TemplateId = ProjectionTemplate.TemplateId }), ProjectionTemplate.Identifier + "/value")
            .ShouldHaveSingleItem().ShouldBeOfType<DvIdentifier>().Id.ShouldBe("123");
        fixture.Diagnostics.Issues.ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember && issue.Severity == FhirConnectIssueSeverity.Warning);
        fixture.Diagnostics.Issues.Select(issue => issue.OpenEhrPath).ShouldBe(
            [ProjectionTemplate.Identifier + "/value/issuer", ProjectionTemplate.Identifier + "/value/type", ProjectionTemplate.Identifier + "/value/assigner"], ignoreOrder: true);
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Lossy);
        fixture.Diagnostics.Issues.ShouldNotContain(issue => issue.Message.Contains("SECRET", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenALeafWithTwoAlternatives_WhenEachIsProjected_ThenTheSelectedAlternativesConstraintDecides()
    {
        // Reading admits a units-only DV_QUANTITY or an attribute-less DV_TEXT; the value's type selects one.
        var fixture = new PlanFixture();
        var scope = fixture.Event(0);
        fixture.StageEvent(scope);

        Stage(fixture, PlanTemplate.Reading + "/value", new DvQuantity { Magnitude = 5, Units = "mm[Hg]", MagnitudeStatus = "<" }, scope).ShouldBeFalse();
        Stage(fixture, PlanTemplate.Reading + "/value", new DvText { Value = "five", Formatting = "text/markdown" }, scope, line: 11).ShouldBeTrue();
        fixture.Build();

        fixture.Issues().ShouldBe(
        [
            (FhirConnectIssueCodes.TemplateConstraint, 10, PlanTemplate.Reading + "/value/magnitude_status"),
            (FhirConnectIssueCodes.UndeclaredMember, 11, PlanTemplate.Reading + "/value/formatting"),
        ]);
    }

    private static bool Stage(PlanFixture fixture, string path, object value, OpenEhrScope? scope = null, int line = 10) =>
        fixture.Plan.Stage(Origin(line), scope ?? OpenEhrScope.Root, [new OpenEhrWrite(fixture.Target(path), value) { Projectable = true }]);

    private static OpenEhrScope StageEvent(PlanFixture fixture)
    {
        var scope = OpenEhrScope.Root.Enter(fixture.Target(ProjectionTemplate.Event), 0);
        fixture.Stage(90, (ProjectionTemplate.History + "/origin", Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        fixture.Stage(91, scope, (ProjectionTemplate.Event, Time("2024-01-02T03:04:05Z"))).ShouldBeTrue();
        return scope;
    }

    // One Unmapped refusal at the member, nothing staged and no drop reported (no tentative warnings).
    private static void ShouldBeRefusedAt(PlanFixture fixture, string path)
    {
        var issue = fixture.Diagnostics.Issues.ShouldHaveSingleItem();
        (issue.Code, issue.Severity, issue.Message, issue.OpenEhrPath).ShouldBe((FhirConnectIssueCodes.TemplateConstraint, FhirConnectIssueSeverity.Warning, AssertionChanged, path));
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Unmapped);
    }
}
