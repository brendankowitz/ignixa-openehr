// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// Guards the converter refusal behind the two approved KDS exceptions in <see cref="KdsParityExceptions"/>.
/// </summary>
public class DataTypeGapGuardTests
{
    private static readonly DataTypeConverter Converter = new();

    [Theory]
    [InlineData("dateTime")]
    [InlineData("instant")]
    public void GivenADateTimeWithoutOffset_WhenConvertingToDateTimeOrInstant_ThenItIsStillUnmapped(string target)
    {
        var result = Converter.ToFhir(new DvDateTime { Value = "2022-02-03T05:05:06" }, target, ConversionOptions.Default);

        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }
}
