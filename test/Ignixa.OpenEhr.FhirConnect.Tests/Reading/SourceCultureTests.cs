// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

/// <summary>
/// A read selects the same occurrences whatever the process culture: decimal values and decimal literals are numbers in
/// FHIR's invariant lexical form, never in the culture's (under de-DE, <c>1.5</c> is not fifteen).
/// </summary>
public class SourceCultureTests
{
    private const string Observation = """
        {"resourceType":"Observation","status":"final","component":[
          {"code":{"text":"a"},"valueQuantity":{"value":1.5}},
          {"code":{"text":"b"},"valueQuantity":{"value":15}},
          {"code":{"text":"c"},"valueInteger":-2}]}
        """;

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void GivenAnotherProcessCulture_WhenADecimalIsCompared_ThenTheSameOccurrenceIsSelected(string culture)
    {
        InCulture(culture, () =>
        {
            var source = SourceFixture.Read(Observation);
            var observation = source.Entries[0].Element;

            source.Select("component.where(value.as(Quantity).value = 1.5).code.text", observation).Select(text => text.Element.Value).ShouldBe(["a"]);
            source.Select("component.where(value.as(Quantity).value = 15).code.text", observation).Select(text => text.Element.Value).ShouldBe(["b"]);
            source.Select("component.where(value.as(integer).exists()).code.text", observation).Select(text => text.Element.Value).ShouldBe(["c"]);
            source.Issues.ShouldBeEmpty();
            CultureInfo.CurrentCulture.Name.ShouldBe(culture); // The read restores the caller's culture.
        });
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public void GivenAnotherProcessCulture_WhenADecimalValueIsRead_ThenItIsTheInvariantNumber(string culture)
    {
        InCulture(culture, () =>
        {
            var source = SourceFixture.Read(Observation);

            source.Select("component.value.as(Quantity).value", source.Entries[0].Element).Select(value => value.Element.Value).ShouldBe([1.5m, 15m]);
            source.Select("component.value.as(integer)", source.Entries[0].Element).Select(value => value.Element.Value).ShouldBe([-2]);
        });
    }

    // Runs the test body under a culture and restores the caller's, whatever happens.
    private static void InCulture(string name, Action body)
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try
        {
            body();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }
}
