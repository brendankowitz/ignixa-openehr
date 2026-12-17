// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Reading the attributes of one value constraint, and what it costs.</summary>
public class WebTemplateValueConstraintTests
{
    private const string CountList = "/content[openEHR-EHR-CLUSTER.sdt_inputs.v1]/items[at0008]/value";

    [Fact]
    public void GivenConstraintWithoutTheAttribute_WhenChildRead_ThenTheScanCostsOneWorkUnit()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var context = OptFixtures.Context(template);
        var before = context.WorkUsed;

        new WebTemplateValueConstraint(OptFixtures.Single(template, CountList), "/p", context).Child("units").ShouldBeNull();

        (context.WorkUsed - before).ShouldBe(1);
    }

    [Fact]
    public void GivenConstraintWithTheAttribute_WhenChildRead_ThenItCostsOneWorkUnit()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var context = OptFixtures.Context(template);
        var before = context.WorkUsed;

        new WebTemplateValueConstraint(OptFixtures.Single(template, CountList), "/p", context).Child("magnitude").ShouldNotBeNull();

        (context.WorkUsed - before).ShouldBe(1);
    }

    [Fact]
    public void GivenNoWorkLeft_WhenChildRead_ThenItIsRefusedBeforeTheScan()
    {
        var template = OptFixtures.Load(OptFixtures.InputConstraints);
        var context = OptFixtures.ContextWithWorkLeft(template, 1);
        context.ChargeWork(1, "/p");

        var refusal = Should.Throw<WebTemplateGenerationException>(
            () => new WebTemplateValueConstraint(OptFixtures.Single(template, CountList), "/p", context).Child("units"));

        refusal.Issue.Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenNoConstraint_WhenChildRead_ThenNothingIsScannedOrCharged()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.InputConstraints));
        var before = context.WorkUsed;

        new WebTemplateValueConstraint(null, "/p", context).Child("magnitude").ShouldBeNull();

        context.WorkUsed.ShouldBe(before);
    }
}
