// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// The client in <see cref="OpenEhrContentFormat.Xml"/> against the real host: what it writes as canonical XML in either
/// namespace the server reads, and what the server answers as XML the client reads back into RM objects.
/// </summary>
public sealed class CanonicalXmlRoundTripTests
{
    [Theory]
    [InlineData(OpenEhrXmlNamespace.V2)]
    [InlineData(OpenEhrXmlNamespace.V1)]
    public async Task GivenAnXmlClient_WhenAnEhrAndItsStatusAreCreatedReadAndUpdated_ThenEveryRepresentationIsXmlAndRoundTrips(OpenEhrXmlNamespace xmlNamespace)
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        var recorder = new RecordingHandler();
        using HttpClient http = factory.CreateDefaultClient(recorder);
        OpenEhrClient client = ClientHosts.XmlClient(http, factory, xmlNamespace);

        OpenEhrWriteResponse<Ehr> created = await client.CreateEhrAsync(ClientFixtures.StatusWithSubject("xml-ins01"), OpenEhrReturn.Representation);
        string ehrId = created.ETag.ShouldNotBeNull();
        OpenEhrResponse<Ehr> ehr = await client.GetEhrAsync(ehrId);
        OpenEhrResponse<EhrStatus> status = await client.GetEhrStatusAsync(ehrId);
        EhrStatus changed = status.Value;
        changed.IsQueryable = false;
        OpenEhrWriteResponse<EhrStatus> updated = await client.UpdateEhrStatusAsync(ehrId, status.ETag!, changed, returnPreference: OpenEhrReturn.Representation);
        OpenEhrResponse<EhrStatus> reread = await client.GetEhrStatusAsync(ehrId);

        AssertWrittenAsXml(recorder.Single(HttpMethod.Post, "/ehr"), xmlNamespace);
        AssertWrittenAsXml(recorder.Single(HttpMethod.Put, "/ehr_status"), xmlNamespace);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.MediaType.ShouldBe("application/xml");
        created.Representation.ShouldNotBeNull().EhrId!.Value.ShouldBe(ehrId);
        ehr.MediaType.ShouldBe("application/xml");
        ehr.Value.EhrId!.Value.ShouldBe(ehrId);
        status.MediaType.ShouldBe("application/xml");
        status.Value.Subject!.ExternalRef!.Id!.Value.ShouldBe("xml-ins01");
        status.ETag.ShouldBe(ehr.Value.EhrStatus!.Id!.Value);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        updated.MediaType.ShouldBe("application/xml");
        updated.Representation.ShouldNotBeNull().IsQueryable.ShouldBeFalse();
        updated.ETag.ShouldNotBe(status.ETag);
        reread.MediaType.ShouldBe("application/xml");
        reread.Value.IsQueryable.ShouldBeFalse();
        reread.Value.IsModifiable.ShouldBeTrue();
        reread.ETag.ShouldBe(updated.ETag);
    }

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V2)]
    [InlineData(OpenEhrXmlNamespace.V1)]
    public async Task GivenAnXmlClient_WhenACompositionIsCreatedReadAndUpdated_ThenEveryRepresentationIsXmlAndRoundTrips(OpenEhrXmlNamespace xmlNamespace)
    {
        await using WebFactory factory = ClientHosts.LocalDemo();
        var recorder = new RecordingHandler();
        using HttpClient http = factory.CreateDefaultClient(recorder);
        OpenEhrClient client = ClientHosts.XmlClient(http, factory, xmlNamespace);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;

        OpenEhrWriteResponse<Rm.Composition> created = await client.CreateCompositionAsync(
            ehrId, ClientFixtures.Evaluation, returnPreference: OpenEhrReturn.Representation);
        string first = created.ETag!;
        string objectUid = ClientFixtures.ObjectIdOf(first);
        OpenEhrResponse<Rm.Composition?> read = await client.GetCompositionAsync(ehrId, objectUid);
        OpenEhrWriteResponse<Rm.Composition> updated = await client.UpdateCompositionAsync(
            ehrId, objectUid, first, ClientFixtures.EvaluationRevised, returnPreference: OpenEhrReturn.Representation);
        OpenEhrResponse<Rm.Composition?> reread = await client.GetCompositionAsync(ehrId, objectUid);
        OpenEhrResponse<Rm.Composition?> firstVersion = await client.GetCompositionAsync(ehrId, first);

        AssertWrittenAsXml(recorder.Single(HttpMethod.Post, "/composition"), xmlNamespace);
        AssertWrittenAsXml(recorder.Single(HttpMethod.Put, $"/composition/{objectUid}"), xmlNamespace);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.MediaType.ShouldBe("application/xml");
        created.Representation.ShouldNotBeNull().Uid!.Value.ShouldBe(first);
        Quantity(created.Representation).ShouldBe(78.5);
        read.MediaType.ShouldBe("application/xml");
        read.Value.ShouldNotBeNull().Name!.Value.ShouldBe("C_Minimal");
        Quantity(read.Value).ShouldBe(78.5);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        updated.MediaType.ShouldBe("application/xml");
        updated.Representation.ShouldNotBeNull().Name!.Value.ShouldBe("D_Minimal");
        Quantity(updated.Representation).ShouldBe(79.3);
        reread.MediaType.ShouldBe("application/xml");
        reread.Value.ShouldNotBeNull().Uid!.Value.ShouldBe(updated.ETag);
        Quantity(reread.Value).ShouldBe(79.3);
        firstVersion.MediaType.ShouldBe("application/xml");
        Quantity(firstVersion.Value.ShouldNotBeNull()).ShouldBe(78.5);
    }

    // The server reads both namespaces and so does the client, so only the request itself shows which one was written.
    private static void AssertWrittenAsXml(RecordingHandler.Written write, OpenEhrXmlNamespace xmlNamespace)
    {
        (string written, string other) = xmlNamespace == OpenEhrXmlNamespace.V2
            ? (OpenEhrXml.V2NamespaceUri, OpenEhrXml.V1NamespaceUri)
            : (OpenEhrXml.V1NamespaceUri, OpenEhrXml.V2NamespaceUri);

        write.MediaType.ShouldBe("application/xml");
        write.Body.ShouldContain(written);
        write.Body.ShouldNotContain(other);
    }

    private static double Quantity(Rm.Composition composition) =>
        composition.Content!.OfType<Evaluation>().Single().Data.ShouldBeOfType<ItemTree>()
            .Items!.OfType<Element>().Single().Value.ShouldBeOfType<DvQuantity>().Magnitude;
}
