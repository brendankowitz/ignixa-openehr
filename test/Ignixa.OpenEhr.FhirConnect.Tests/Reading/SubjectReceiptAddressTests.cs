// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SubjectReceiptAddressTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenQualifyingUriAndRootAlias_WhenProjectedInEitherOrder_ThenTheReceiptKeepsTheBase(bool localFirst)
    {
        const string Local = "Patient/p";
        const string Absolute = "https://example.org/fhir/Patient/p";
        string[] keys = localFirst ? [Local, Absolute] : [Absolute, Local];

        SubjectLiteral.PreferredPatientAddress(keys).ShouldBe(new FhirSubjectIdentity("Patient", "p", "https://example.org/fhir/"));
    }
}
