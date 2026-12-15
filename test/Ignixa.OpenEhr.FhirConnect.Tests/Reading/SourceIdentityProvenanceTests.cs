// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceIdentityProvenanceTests
{
    [Fact]
    public void GivenChoiceSubject_WhenRead_ThenItsReferenceIsChecked()
    {
        const string Literal = "https://example.org/fhir/Group/g";
        var before = UriIdentity.CanonicalizedChars;
        var source = SourceFixture.Read($$$"""{"resourceType":"ActivityDefinition","status":"active","subjectReference":{"reference":"{{{Literal}}}"}}""");

        source.IsRefused.ShouldBeFalse();
        (UriIdentity.CanonicalizedChars - before).ShouldBe(Literal.Length);
    }
}
