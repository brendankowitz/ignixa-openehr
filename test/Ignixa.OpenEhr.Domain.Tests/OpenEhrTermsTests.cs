// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class OpenEhrTermsTests
{
    [Fact]
    public void GivenChangeTypeCodes_WhenRead_ThenMatchTheOpenEhrTerminology()
    {
        OpenEhrTerms.Creation.ShouldBe("249");
        OpenEhrTerms.Amendment.ShouldBe("250");
        OpenEhrTerms.Modification.ShouldBe("251");
        OpenEhrTerms.Synthesis.ShouldBe("252");
        OpenEhrTerms.Unknown.ShouldBe("253");
        OpenEhrTerms.Deleted.ShouldBe("523");
        OpenEhrTerms.Attestation.ShouldBe("666");
    }

    [Fact]
    public void GivenLifecycleStateCodes_WhenRead_ThenMatchTheOpenEhrTerminology()
    {
        OpenEhrTerms.Complete.ShouldBe("532");
        OpenEhrTerms.Incomplete.ShouldBe("553");
        OpenEhrTerms.LifecycleDeleted.ShouldBe("523");
    }

    [Fact]
    public void GivenRubrics_WhenRead_ThenMatchTheOpenEhrTerminology()
    {
        OpenEhrTerms.TerminologyId.ShouldBe("openehr");
        OpenEhrTerms.CreationRubric.ShouldBe("creation");
        OpenEhrTerms.AmendmentRubric.ShouldBe("amendment");
        OpenEhrTerms.ModificationRubric.ShouldBe("modification");
        OpenEhrTerms.SynthesisRubric.ShouldBe("synthesis");
        OpenEhrTerms.UnknownRubric.ShouldBe("unknown");
        OpenEhrTerms.DeletedRubric.ShouldBe("deleted");
        OpenEhrTerms.AttestationRubric.ShouldBe("attestation");
        OpenEhrTerms.CompleteRubric.ShouldBe("complete");
        OpenEhrTerms.IncompleteRubric.ShouldBe("incomplete");
        OpenEhrTerms.LifecycleDeletedRubric.ShouldBe("deleted");
    }

    [Theory]
    [InlineData("249", "creation")]
    [InlineData("250", "amendment")]
    [InlineData("251", "modification")]
    [InlineData("252", "synthesis")]
    [InlineData("253", "unknown")]
    [InlineData("523", "deleted")]
    [InlineData("666", "attestation")]
    public void GivenChangeTypeCode_WhenItsRubricIsLookedUp_ThenTheOpenEhrRubricIsFound(string code, string rubric)
    {
        OpenEhrTerms.TryGetChangeTypeRubric(code, out string? found).ShouldBeTrue();

        found.ShouldBe(rubric);
    }

    [Theory]
    [InlineData("532", "complete")]
    [InlineData("553", "incomplete")]
    [InlineData("523", "deleted")]
    public void GivenLifecycleStateCode_WhenItsRubricIsLookedUp_ThenTheOpenEhrRubricIsFound(string code, string rubric)
    {
        OpenEhrTerms.TryGetLifecycleStateRubric(code, out string? found).ShouldBeTrue();

        found.ShouldBe(rubric);
    }

    [Theory]
    [InlineData("532")]
    [InlineData("")]
    [InlineData("CREATION")]
    public void GivenCodeThatIsNoChangeType_WhenItsRubricIsLookedUp_ThenNothingIsFound(string code)
    {
        OpenEhrTerms.TryGetChangeTypeRubric(code, out string? found).ShouldBeFalse();

        found.ShouldBeNull();
    }

    [Theory]
    [InlineData("249")]
    [InlineData("251")]
    [InlineData("")]
    public void GivenCodeThatIsNoLifecycleState_WhenItsRubricIsLookedUp_ThenNothingIsFound(string code)
    {
        OpenEhrTerms.TryGetLifecycleStateRubric(code, out string? found).ShouldBeFalse();

        found.ShouldBeNull();
    }
}
