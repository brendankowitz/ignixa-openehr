// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TemplateProtectionResultTests
{
    [Fact]
    public void GivenNoMismatchedTemplateId_WhenBuilt_ThenItIsASuccess()
    {
        new TemplateProtectionResult([]).IsSuccess.ShouldBeTrue();
        TemplateProtectionResult.Protected.IsSuccess.ShouldBeTrue();
        TemplateProtectionResult.Protected.MismatchedTemplateIds.ShouldBeEmpty();
    }

    [Fact]
    public void GivenMismatchedTemplateIds_WhenBuilt_ThenItIsNoSuccessAndListsEachOnceInOrdinalOrder()
    {
        var result = new TemplateProtectionResult(["vitals", "Vitals", "labs", "vitals", "vitals "]);

        result.IsSuccess.ShouldBeFalse();
        result.MismatchedTemplateIds.ShouldBe(["Vitals", "labs", "vitals", "vitals "]);
    }

    [Fact]
    public void GivenAMutableList_WhenItChangesAfterTheResultIsBuilt_ThenTheResultKeepsItsCopy()
    {
        List<string> templateIds = ["vitals"];
        var result = new TemplateProtectionResult(templateIds);

        templateIds.Add("labs");

        result.MismatchedTemplateIds.ShouldBe(["vitals"]);
        result.MismatchedTemplateIds.ShouldNotBeAssignableTo<List<string>>();
    }

    [Fact]
    public void GivenANullListOrId_WhenBuilt_ThenItThrows()
    {
        Should.Throw<ArgumentNullException>(() => new TemplateProtectionResult(null!));
        Should.Throw<ArgumentException>(() => new TemplateProtectionResult(["vitals", null!]));
    }
}
