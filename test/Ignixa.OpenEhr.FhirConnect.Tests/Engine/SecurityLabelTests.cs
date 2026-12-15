// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>The construction rules of <see cref="SecurityLabel"/> and of <see cref="ToOpenEhrSettings.CarriedSecurityLabels"/>.</summary>
public class SecurityLabelTests
{
    [Fact]
    public void GivenTwoLabelsWithTheSameSystemAndCode_WhenCompared_ThenTheyAreEqual()
    {
        new SecurityLabel("urn:a", "x").ShouldBe(new SecurityLabel("urn:a", "x"));
        new SecurityLabel("urn:a", "x").GetHashCode().ShouldBe(new SecurityLabel("urn:a", "x").GetHashCode());
    }

    [Theory]
    [InlineData("urn:a", "X")]
    [InlineData("URN:a", "x")]
    public void GivenLabelsThatDifferOnlyInCase_WhenCompared_ThenTheyAreDifferent(string system, string code) =>
        new SecurityLabel(system, code).ShouldNotBe(new SecurityLabel("urn:a", "x"));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenAnEmptySystemOrCode_WhenALabelIsCreated_ThenItIsRefused(string empty)
    {
        Should.Throw<ArgumentException>(() => new SecurityLabel(empty, "x"));
        Should.Throw<ArgumentException>(() => new SecurityLabel("urn:a", empty));
    }

    [Fact]
    public void GivenANullSystemOrCode_WhenALabelIsCreated_ThenItIsRefused()
    {
        Should.Throw<ArgumentNullException>(() => new SecurityLabel(null!, "x"));
        Should.Throw<ArgumentNullException>(() => new SecurityLabel("urn:a", null!));
        Should.Throw<ArgumentNullException>(() => new SecurityLabel("urn:a", "x") with { Code = null! });
        Should.Throw<ArgumentException>(() => new SecurityLabel("urn:a", "x") with { System = " " });
    }

    [Fact]
    public void GivenNoSettings_WhenTheCarriedLabelsAreRead_ThenThereAreNone()
    {
        new ToOpenEhrSettings().CarriedSecurityLabels.ShouldBeEmpty();
        ToOpenEhrSettings.Default.CarriedSecurityLabels.ShouldBeEmpty();
    }

    [Fact]
    public void GivenASetWithANullLabel_WhenItIsAssigned_ThenItIsRefused()
    {
        Should.Throw<ArgumentNullException>(() => new ToOpenEhrSettings { CarriedSecurityLabels = null! });
        Should.Throw<ArgumentException>(() => new ToOpenEhrSettings { CarriedSecurityLabels = new List<SecurityLabel> { new("urn:a", "x"), null! }.ToHashSet() });
    }

    [Fact]
    public void GivenASetAssignedToTheSettings_WhenTheCallersSetChanges_ThenTheSettingsDoNot()
    {
        var original = new HashSet<SecurityLabel> { new("urn:a", "x") };
        var settings = new ToOpenEhrSettings { CarriedSecurityLabels = original };

        original.Add(new SecurityLabel("urn:a", "y"));

        settings.CarriedSecurityLabels.ShouldBe([new SecurityLabel("urn:a", "x")]);
        (settings.CarriedSecurityLabels is HashSet<SecurityLabel>).ShouldBeFalse();
    }
}
