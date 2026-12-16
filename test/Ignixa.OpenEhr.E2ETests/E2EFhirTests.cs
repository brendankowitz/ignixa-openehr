// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Net;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The parsing the FHIR scenarios do on the FHIR server's answers. Pure functions of a JSON body, so these need no stack:
/// they are not E2E tests and run in CI.
/// </summary>
public sealed class E2EFhirTests
{
    private const string Answer = "the FHIR server's answer to PUT Observation/o1";

    [Fact]
    public void GivenResourceWithMetaVersionId_WhenVersionId_ThenItIsThatVersionId()
    {
        JsonNode resource = Parse("""{"resourceType":"Observation","id":"o1","meta":{"versionId":"2"}}""");

        E2EFhir.VersionId(resource, Answer).ShouldBe("2");
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","id":"o1"}""")]
    [InlineData("""{"resourceType":"Observation","id":"o1","meta":null}""")]
    public void GivenResourceWithoutMeta_WhenVersionId_ThenItFailsNamingTheMissingMeta(string json)
    {
        ShouldAssertException failure = Should.Throw<ShouldAssertException>(() => E2EFhir.VersionId(Parse(json), Answer));

        failure.Message.ShouldContain($"{Answer} has no meta");
        failure.Message.ShouldNotContain("meta.versionId");
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","id":"o1","meta":{}}""")]
    [InlineData("""{"resourceType":"Observation","id":"o1","meta":{"versionId":null}}""")]
    public void GivenMetaWithoutVersionId_WhenVersionId_ThenItFailsNamingTheMissingVersionId(string json)
    {
        ShouldAssertException failure = Should.Throw<ShouldAssertException>(() => E2EFhir.VersionId(Parse(json), Answer));

        failure.Message.ShouldContain($"{Answer} has no meta.versionId");
    }

    // An openEHR error entry without its text is a broken answer, not an empty message a ShouldContain could step over.
    [Fact]
    public async Task GivenErrorEntryWithoutValue_WhenReadError_ThenItFailsNamingTheEntry()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("""{"message":"m","code":422,"errors":[{"value":"first"},{"_type":"DV_CODED_TEXT"}]}"""),
        };

        // Assert.ThrowsAsync, not Should.ThrowAsync: Shouldly rethrows its own exception raised inside the delegate.
        ShouldAssertException failure = await Assert.ThrowsAsync<ShouldAssertException>(
            () => E2EFhir.ReadErrorAsync(response, HttpStatusCode.UnprocessableEntity, "m", CancellationToken.None));

        failure.Message.ShouldContain("errors[1] of the 422 answer has no value");
    }

    [Fact]
    public async Task GivenErrorEntriesWithValues_WhenReadError_ThenItReturnsTheirTexts()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("""{"message":"m","code":422,"errors":[{"value":"first"},{"value":"second"}]}"""),
        };

        IReadOnlyList<string> errors = await E2EFhir.ReadErrorAsync(response, HttpStatusCode.UnprocessableEntity, "m", CancellationToken.None);

        errors.ShouldBe(["first", "second"]);
    }

    private static JsonNode Parse(string json) => JsonNode.Parse(json).ShouldNotBeNull();
}
