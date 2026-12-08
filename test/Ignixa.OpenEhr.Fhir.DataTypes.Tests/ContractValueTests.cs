// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests;

/// <summary>Construction invariants of the public C-DT@1 values.</summary>
public class ContractValueTests
{
    private static readonly ConversionIssue Warning = new("Quantity.comparator", ConversionIssueSeverity.Warning, "m#r", "dropped");
    private static readonly ConversionIssue Fatal = new("Quantity", ConversionIssueSeverity.Fatal, ledgerRow: null, "malformed");
    private static readonly FhirValue Value = new("boolean", FhirVersion.R4, JsonValue.Create(true), primitiveElement: null);

    [Fact]
    public void GivenConsistentArguments_WhenConstructingResults_ThenEachFidelityIsAccepted()
    {
        new ConversionResult<FhirValue>(Value, Fidelity.Lossless, []).Issues.ShouldBeEmpty();
        new ConversionResult<FhirValue>(Value, Fidelity.Lossy, [Warning]).Issues.ShouldBe([Warning]);
        new ConversionResult<FhirValue>(null, Fidelity.Unmapped, [Fatal, Warning]).Value.ShouldBeNull();
    }

    [Fact]
    public void GivenInconsistentArguments_WhenConstructingResult_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(null, Fidelity.Lossless, []));
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(Value, Fidelity.Lossless, [Warning]));
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(Value, Fidelity.Lossy, []));
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(Value, Fidelity.Lossy, [Fatal]));
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(Value, Fidelity.Unmapped, [Fatal]));
        Should.Throw<ArgumentException>(() => new ConversionResult<FhirValue>(null, Fidelity.Unmapped, [Warning]));
        Should.Throw<ArgumentOutOfRangeException>(() => new ConversionResult<FhirValue>(Value, (Fidelity)42, []));
    }

    [Fact]
    public void GivenCallerIssueList_WhenItChangesAfterConstruction_ThenResultIssuesAreUnchanged()
    {
        List<ConversionIssue> issues = [Warning];
        var result = new ConversionResult<FhirValue>(Value, Fidelity.Lossy, issues);

        issues.Add(Fatal);

        result.Issues.ShouldBe([Warning]);
    }

    [Fact]
    public void GivenBlankText_WhenConstructingIssueOrFhirValue_ThenArgumentExceptionIsThrown()
    {
        Should.Throw<ArgumentException>(() => new ConversionIssue(" ", ConversionIssueSeverity.Fatal, null, "m"));
        Should.Throw<ArgumentException>(() => new ConversionIssue("p", ConversionIssueSeverity.Fatal, null, ""));
        Should.Throw<ArgumentException>(() => new ConversionIssue("p", ConversionIssueSeverity.Fatal, " ", "m"));
        Should.Throw<ArgumentOutOfRangeException>(() => new ConversionIssue("p", (ConversionIssueSeverity)9, null, "m"));
        Should.Throw<ArgumentException>(() => new FhirValue("", FhirVersion.R4, JsonValue.Create(true), null));
        Should.Throw<ArgumentNullException>(() => new FhirValue("boolean", FhirVersion.R4, null!, null));
    }

    [Fact]
    public void GivenDefaultOptions_WhenRead_ThenTargetIsR4()
    {
        ConversionOptions.Default.FhirVersion.ShouldBe(FhirVersion.R4);
        new ConversionOptions().FhirVersion.ShouldBe(FhirVersion.R4);
    }

    [Fact]
    public void GivenDefaultOptions_WhenRead_ThenCodingDisplayAndQuantityUnitKeepTheStrictForms()
    {
        ConversionOptions.Default.CodingDisplay.ShouldBe(CodingDisplayPolicy.PreferredTermOnly);
        ConversionOptions.Default.QuantityUnit.ShouldBe(QuantityUnitPolicy.DisplayNameOnly);
    }

    [Fact]
    public void GivenUndefinedPolicyValue_WhenSettingCodingDisplayOrQuantityUnit_ThenArgumentOutOfRangeIsThrown()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { CodingDisplay = (CodingDisplayPolicy)42 });
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { QuantityUnit = (QuantityUnitPolicy)42 });
    }

    [Theory]
    [InlineData(FhirVersion.Stu3)]
    [InlineData(FhirVersion.R4B)]
    [InlineData(FhirVersion.R6)]
    [InlineData(FhirVersion.Unspecified)]
    public void GivenUnsupportedTargetVersion_WhenSettingOptions_ThenArgumentOutOfRangeIsThrown(FhirVersion version)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ConversionOptions.Default with { FhirVersion = version });
    }
}
