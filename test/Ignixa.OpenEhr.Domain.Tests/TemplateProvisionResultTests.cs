// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class TemplateProvisionResultTests
{
    [Fact]
    public void GivenOutcomes_WhenBuilt_ThenTheyAreKeptInTheirOrderDuplicatesIncluded()
    {
        var result = new TemplateProvisionResult(
            [TemplateProvisionOutcome.Differs, TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Existing]);

        result.Outcomes.ShouldBe(
            [TemplateProvisionOutcome.Differs, TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Existing]);
    }

    [Fact]
    public void GivenAMutableList_WhenItChangesAfterTheResultIsBuilt_ThenTheResultKeepsItsCopy()
    {
        List<TemplateProvisionOutcome> outcomes = [TemplateProvisionOutcome.Added];
        var result = new TemplateProvisionResult(outcomes);

        outcomes[0] = TemplateProvisionOutcome.Differs;
        outcomes.Add(TemplateProvisionOutcome.Existing);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Added]);
        result.Outcomes.ShouldNotBeAssignableTo<List<TemplateProvisionOutcome>>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void GivenAValueThatIsNotANamedOutcome_WhenBuilt_ThenItThrowsArgumentOutOfRangeException(int value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new TemplateProvisionResult([TemplateProvisionOutcome.Added, (TemplateProvisionOutcome)value]));
    }

    [Fact]
    public void GivenANullList_WhenBuilt_ThenItThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => new TemplateProvisionResult(null!));
    }

    [Fact]
    public void GivenTheOutcomeEnum_WhenItsMembersAreListed_ThenThereAreExactlyAddedExistingAndDiffersWithoutAZeroValue()
    {
        Enum.GetValues<TemplateProvisionOutcome>().ShouldBe(
            [TemplateProvisionOutcome.Added, TemplateProvisionOutcome.Existing, TemplateProvisionOutcome.Differs]);
        ((int)TemplateProvisionOutcome.Added).ShouldBe(1);
    }
}
