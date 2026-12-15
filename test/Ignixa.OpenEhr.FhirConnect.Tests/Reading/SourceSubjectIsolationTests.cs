// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceSubjectIsolationTests
{
    [Theory]
    [InlineData("urn:example:entries/Observation/o1", "urn:example:entries/Observation/o2", "Patient/p")]
    [InlineData(null, "http://x..example/fhir/Observation/o2", "Patient/p")]
    [InlineData("urn:example:entries/Observation/o1", "urn:example:entries/Observation/o2", "Patient/p/_history/2")]
    public void GivenOneSuppliedPatient_WhenSeparateOriginsCannotProveTheTwoSubjectsAgree_ThenF151Refuses(
        string? firstUrl, string secondUrl, string literal)
    {
        // One chart, no competing patient. In the history case only version 1 is supplied. These are
        // accepted over-refusals, not evidence that the two visits name different people.
        var bundle = SourceFixture.Parse($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p","meta":{"versionId":"1"}}},
              {"resource":{"resourceType":"Observation","id":"o1","subject":{"reference":"{{{{literal}}}}"}}},
              {"fullUrl":"{{{{secondUrl}}}}","resource":{"resourceType":"Observation","id":"o2","subject":{"reference":"{{{{literal}}}}"}}}]}
            """);
        if (firstUrl is not null)
        {
            bundle["entry"]![1]!["fullUrl"] = firstUrl;
        }

        var source = SourceFixture.Read(bundle);

        source.Entries.ShouldBeEmpty();
        source.Codes()[^1].ShouldBe((FhirConnectIssueCodes.InvalidValue, "Bundle.entry"));
        source.Issues[^1].Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        source.Issues[^1].Message.ShouldContain("one subject is not established");
    }
}
