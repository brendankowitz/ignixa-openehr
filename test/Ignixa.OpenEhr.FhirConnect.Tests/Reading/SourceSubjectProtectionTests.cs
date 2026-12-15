// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceSubjectProtectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenWithheldSubjectEvidence_WhenOnlyItsValuesChange_ThenDispositionIsIdentical(bool protectedOwner)
    {
        const string Meta = """{"security":[{"system":"urn:labels","code":"restricted"}]}""";
        const string Visible = """{"resourceType":"Observation","subject":{"reference":"Patient/p","identifier":{"system":"urn:mrn","value":"1"}}}""";
        foreach (var (id, value) in new[] { ("p", "1"), ("q", "1"), ("p", "2"), ("q", "2") })
        {
            var hidden = protectedOwner
                ? $$$$"""{"resourceType":"Observation","meta":{{{{Meta}}}},"subject":{"reference":"Patient/{{{{id}}}}","identifier":{"system":"urn:mrn","value":"{{{{value}}}}"}}}"""
                : $$$"""{"resourceType":"Patient","id":"p","meta":{{{Meta}}},"identifier":[{"system":"urn:mrn","value":"{{{value}}}"}],"generalPractitioner":[{"reference":"Practitioner/{{{id}}}"}]}""";
            var json = $$$"""{"resourceType":"Bundle","entry":[{"resource":{{{Visible}}}},{"resource":{{{hidden}}}}]}""";
            var source = FhirSourceReader.Read(Encoding.UTF8.GetBytes(json), FhirVersion.R4, CancellationToken.None,
                new SourceProtection(ToOpenEhrSettings.Default.CarriedSecurityLabels));

            source.IsRefused.ShouldBeTrue();
            source.Entries.ShouldBeEmpty();
            source.Codes().ShouldBe([(FhirConnectIssueCodes.ResourceWithheld, "Bundle.entry")]);
        }
    }
}
