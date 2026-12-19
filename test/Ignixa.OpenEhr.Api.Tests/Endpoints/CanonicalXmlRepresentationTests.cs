// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using System.Xml.XPath;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// Canonical XML on the RM resources of the EHR API (ITS-REST 1.1.0 overview, "Data representation"): <c>Accept</c> selects
/// canonical JSON (the default) or canonical XML for every RM response body, and <c>Content-Type</c>, independently, selects
/// how an EHR_STATUS, COMPOSITION or NewContribution request body is read.
/// </summary>
public sealed class CanonicalXmlRepresentationTests
{
    private const string Base = SingleTenantBase;
    private const string Json = "application/json";
    private const string Xml = "application/xml";
    private const string SubjectId = "xml-subject";
    private const string Secret = "Zq7Secret";
    private const string SystemId = "ignixa-openehr";
    private const string TemplateId = "minimal_evaluation.en.v1";
    private const string EhrId = "4f2a6c4e-6a43-4c7b-a1c4-0b3f2a1d9e10";
    private const string VersionedObjectUid = "5b1e9a3d-2c4f-4e8a-9b7d-6f0c1e2d3a4b";
    private const string NotAcceptable = "The requested media type is not supported; this resource produces application/json, application/xml.";
    private const string IdentifierNotAcceptable = "The requested media type is not supported; with this Prefer, this resource produces application/json.";
    private const string NotXmlExpressible = "The requested media type is not supported; this resource has content canonical XML cannot carry, so it is produced as application/json only.";

    // U+0000 as canonical JSON writes it: JSON carries it, XML 1.0 has no character for it.
    private const string NulSubjectJson = "xml\\u0000subject";
    private const string NulNameJson = "C_\\u0000Minimal";

    private static readonly XNamespace V2 = OpenEhrXml.V2NamespaceUri;
    private static readonly XNamespace V1 = OpenEhrXml.V1NamespaceUri;
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    // Every RM resource read: its path ({ehr}, {status}, {composition}, {object} and {contribution} are the arranged ids), the
    // root element of its canonical XML and the RM type its body has.
    public static TheoryData<string, string, string> RmReads => new()
    {
        { "ehr/{ehr}", "ehr", "EHR" },
        { $"ehr?subject_id={SubjectId}&subject_namespace=examples", "ehr", "EHR" },
        { "ehr/{ehr}/ehr_status", "ehr_status", "EHR_STATUS" },
        { "ehr/{ehr}/ehr_status/{status}", "ehr_status", "EHR_STATUS" },
        { "ehr/{ehr}/versioned_ehr_status", "versioned_ehr_status", "VERSIONED_EHR_STATUS" },
        { "ehr/{ehr}/versioned_ehr_status/revision_history", "revision_history", "REVISION_HISTORY" },
        { "ehr/{ehr}/versioned_ehr_status/version", "version", "ORIGINAL_VERSION<EHR_STATUS>" },
        { "ehr/{ehr}/versioned_ehr_status/version/{status}", "version", "ORIGINAL_VERSION<EHR_STATUS>" },
        { "ehr/{ehr}/composition/{composition}", "composition", "COMPOSITION" },
        { "ehr/{ehr}/versioned_composition/{object}", "versioned_composition", "VERSIONED_COMPOSITION" },
        { "ehr/{ehr}/versioned_composition/{object}/revision_history", "revision_history", "REVISION_HISTORY" },
        { "ehr/{ehr}/versioned_composition/{object}/version", "version", "ORIGINAL_VERSION<COMPOSITION>" },
        { "ehr/{ehr}/versioned_composition/{object}/version/{composition}", "version", "ORIGINAL_VERSION<COMPOSITION>" },
        { "ehr/{ehr}/contribution/{contribution}", "contribution", "CONTRIBUTION" },
    };

    // The reads whose body holds the EHR_STATUS of ArrangeInexpressibleAsync, and whether the EHR embeds it.
    public static TheoryData<string, bool> InexpressibleReads => new()
    {
        { "ehr/{ehr}/ehr_status", false },
        { "ehr/{ehr}/ehr_status/{status}", false },
        { "ehr/{ehr}/versioned_ehr_status/version", false },
        { "ehr/{ehr}/versioned_ehr_status/version/{status}", false },
        { "ehr/{ehr}", true },
    };

    // Every kind of committed write whose representation holds text XML cannot carry: method, path, body (a key of
    // InexpressibleBody), If-Match, the minimal status, whether the EHR embeds its status, the revision history of what
    // was written ({written} is the written ETag uid, {written-object} its object id) and how many versions it has.
    public static TheoryData<string, string, string, string?, HttpStatusCode, bool, string, int> InexpressibleWrites => new()
    {
        { "PUT", "ehr/{ehr}/ehr_status", "status", "{status}", HttpStatusCode.NoContent, false, "ehr/{ehr}/versioned_ehr_status/revision_history", 2 },
        { "POST", "ehr", "status", null, HttpStatusCode.Created, true, "ehr/{written}/versioned_ehr_status/revision_history", 1 },
        { "POST", "ehr/{ehr}/composition", "composition", null, HttpStatusCode.Created, false, "ehr/{ehr}/versioned_composition/{written-object}/revision_history", 1 },
    };

    // The same writes and the status that answers them with a representation.
    public static TheoryData<string, string, string, string?, HttpStatusCode, bool> InexpressibleRepresentations => new()
    {
        { "PUT", "ehr/{ehr}/ehr_status", "status", "{status}", HttpStatusCode.OK, false },
        { "POST", "ehr", "status", null, HttpStatusCode.Created, true },
        { "POST", "ehr/{ehr}/composition", "composition", null, HttpStatusCode.Created, false },
    };

    // Every write that answers with a representation: method, path, body ("" for none, else a key of Body), If-Match, the
    // success status and the root element of the canonical XML answer.
    public static TheoryData<string, string, string, string?, HttpStatusCode, string> RmWrites => new()
    {
        { "POST", "ehr", string.Empty, null, HttpStatusCode.Created, "ehr" },
        { "PUT", "ehr/{new}", string.Empty, null, HttpStatusCode.Created, "ehr" },
        { "PUT", "ehr/{ehr}/ehr_status", "status", "{status}", HttpStatusCode.OK, "ehr_status" },
        { "POST", "ehr/{ehr}/composition", "composition", null, HttpStatusCode.Created, "composition" },
        { "PUT", "ehr/{ehr}/composition/{object}", "revised", "{composition}", HttpStatusCode.OK, "composition" },
        { "POST", "ehr/{ehr}/contribution", "contribution", null, HttpStatusCode.Created, "contribution" },
    };

    // Every write whose body may be canonical XML: method, path, body (a key of Body) and If-Match.
    private static readonly (string Method, string Path, string Body, string? IfMatch)[] XmlWriteRows =
    [
        ("POST", "ehr", "status", null),
        ("PUT", "ehr/{new}", "status", null),
        ("PUT", "ehr/{ehr}/ehr_status", "status", "{status}"),
        ("POST", "ehr/{ehr}/composition", "composition", null),
        ("PUT", "ehr/{ehr}/composition/{object}", "revised", "{composition}"),
    ];

    // The same writes with well-formed ids and nothing arranged, for answers given before anything is read or sent, and
    // the RM type each reads.
    private static readonly (string Method, string Uri, string RmType, string? IfMatch)[] UnarrangedXmlWriteRows =
    [
        ("POST", $"{Base}/ehr", "EHR_STATUS", null),
        ("PUT", $"{Base}/ehr/{EhrId}", "EHR_STATUS", null),
        ("PUT", $"{Base}/ehr/{EhrId}/ehr_status", "EHR_STATUS", $"\"{EhrId}::{SystemId}::1\""),
        ("POST", $"{Base}/ehr/{EhrId}/composition", "COMPOSITION", null),
        ("PUT", $"{Base}/ehr/{EhrId}/composition/{VersionedObjectUid}", "COMPOSITION", $"\"{VersionedObjectUid}::{SystemId}::1\""),
        ("POST", $"{Base}/ehr/{EhrId}/contribution", "CONTRIBUTION", null),
    ];

    // Bodies that are not canonical XML: unclosed, with a DTD, of no RM type, in a foreign namespace, JSON, and blank.
    private static readonly string[] NotCanonicalXmlBodies =
    [
        $"<ehr_status>{Secret}",
        $"<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY s \"{Secret}\">]><ehr_status xmlns=\"{OpenEhrXml.V2NamespaceUri}\">&s;</ehr_status>",
        $"<unknown xmlns=\"{OpenEhrXml.V2NamespaceUri}\"><value>{Secret}</value></unknown>",
        $"<ehr_status xmlns=\"urn:{Secret}\"/>",
        "{\"_type\":\"EHR_STATUS\",\"name\":{\"value\":\"" + Secret + "\"}}",
        " ",
    ];

    // Every write that can answer with an identifier, with a well-formed canonical JSON body, ids and If-Match.
    public static TheoryData<string, string, string, string?> IdentifierWrites => new()
    {
        { "POST", $"{Base}/ehr", "status", null },
        { "PUT", $"{Base}/ehr/{EhrId}", "status", null },
        { "PUT", $"{Base}/ehr/{EhrId}/ehr_status", "status", $"\"{EhrId}::{SystemId}::1\"" },
        { "POST", $"{Base}/ehr/{EhrId}/composition", "composition", null },
        { "PUT", $"{Base}/ehr/{EhrId}/composition/{VersionedObjectUid}", "revised", $"\"{VersionedObjectUid}::{SystemId}::1\"" },
        { "POST", $"{Base}/ehr/{EhrId}/contribution", "contribution", null },
    };

    [Theory]
    [MemberData(nameof(RmReads))]
    public async Task GivenAcceptXml_WhenAnRmResourceIsRead_ThenItIsTheJsonResourceAsCanonicalXmlInTheV2Namespace(string path, string root, string rmType)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);
        string uri = arranged.Uri(path);

        using HttpResponseMessage json = await client.SendJsonAsync(HttpMethod.Get, uri);
        using HttpResponseMessage xml = await client.SendJsonAsync(HttpMethod.Get, uri, null, Header("Accept", Xml));

        json.StatusCode.ShouldBe(HttpStatusCode.OK, await json.Content.ReadAsStringAsync());
        xml.StatusCode.ShouldBe(HttpStatusCode.OK, await xml.Content.ReadAsStringAsync());
        json.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Json);
        xml.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Xml);
        xml.Content.Headers.ContentType.CharSet.ShouldBe("utf-8");
        string text = await xml.Content.ReadAsStringAsync();
        XDocument.Parse(text).Root.ShouldNotBeNull().Name.ShouldBe(V2 + root);
        text.ShouldBe(OpenEhrXml.Serialize(FromJson(await json.Content.ReadAsStringAsync(), rmType)));
        xml.Headers.ETag.ShouldBe(json.Headers.ETag);
        xml.Content.Headers.LastModified.ShouldBe(json.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData(null, Json)]
    [InlineData(Json, Json)]
    [InlineData(Xml, Xml)]
    [InlineData("*/*", Json)]
    [InlineData("application/*", Json)]
    [InlineData("application/json, application/xml", Json)]
    [InlineData("application/xml, application/json", Json)]
    [InlineData("application/xml, application/json;q=0.5", Xml)]
    [InlineData("application/json;q=0.5, application/xml", Xml)]
    [InlineData("application/xml;q=0.5, application/json", Json)]
    [InlineData("application/xml, */*", Xml)]
    [InlineData("application/xml, */*;q=0.1", Xml)]
    [InlineData("application/xml;q=bogus, */*", Json)]
    [InlineData("broken application/json, application/xml;q=0.5", Xml)]
    [InlineData("application/xml;q=0.5, */*", Json)]
    [InlineData("application/xml;q=0, */*", Json)]
    [InlineData("application/json;q=0, */*", Xml)]
    [InlineData("application/json;q=0, application/*", Xml)]
    [InlineData("text/html, application/xhtml+xml, application/xml;q=0.9, */*;q=0.8", Xml)]
    [InlineData("text/plain, application/xml;q=0.2", Xml)]
    public async Task GivenAnAccept_WhenAnEhrIsRead_ThenTheBestQualityThenMostSpecificRepresentationIsReturned(string? accept, string expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = accept is null
            ? await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}")
            : await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}", null, Header("Accept", accept));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(expected);
    }

    // The web template formats get their media types now, but no route produces them yet.
    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/json;q=0, application/xml;q=0")]
    [InlineData("application/json;q=bogus")]
    [InlineData("broken application/json")]
    [InlineData("application/json;q=0.8;q=0.7, application/xml;q=1.001")]
    [InlineData("application/xml;q=\"1\"")]
    [InlineData("application/*;q=0, text/*")]
    [InlineData("text/xml")]
    [InlineData(OpenEhrMediaTypes.WebTemplate)]
    [InlineData(OpenEhrMediaTypes.FlatWebTemplate)]
    [InlineData(OpenEhrMediaTypes.StructuredWebTemplate)]
    public async Task GivenAnAcceptOfNeitherJsonNorXml_WhenAnRmResourceIsRead_Then406NamingBoth(string accept)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status", null, Header("Accept", accept));

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(NotAcceptable);
        response.Headers.Vary.ShouldBe(["Accept"]);
    }

    [Fact]
    public async Task GivenWhitespaceInARawAcceptWeightAssignment_WhenAnRmResourceIsRead_ThenFixed406()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        string ehrId = await client.CreateEhrAsync();

        // HttpClient normalizes legal media-type parameter whitespace before TestServer sees it.
        HttpContext response = await factory.Server.SendAsync(context =>
        {
            context.Request.Method = HttpMethods.Get;
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("localhost");
            context.Request.Path = $"{Base}/ehr/{ehrId}/ehr_status";
            context.Request.Headers.Accept = "application/json;q = 0.8";
        });

        using Stream body = response.Response.Body;
        response.Response.StatusCode.ShouldBe(StatusCodes.Status406NotAcceptable);
        response.Response.Headers.Vary.ToArray().ShouldBe(["Accept"]);
        using JsonDocument error = await JsonDocument.ParseAsync(body);
        error.RootElement.GetProperty("message").GetString().ShouldBe(NotAcceptable);
    }

    [Fact]
    public void GivenTheWebTemplateMediaTypes_WhenNamed_ThenTheyAreTheExactSpecMediaTypes()
    {
        OpenEhrMediaTypes.Json.ShouldBe("application/json");
        OpenEhrMediaTypes.Xml.ShouldBe("application/xml");
        OpenEhrMediaTypes.WebTemplate.ShouldBe("application/openehr.wt+json");
        OpenEhrMediaTypes.FlatWebTemplate.ShouldBe("application/openehr.wt.flat+json");
        OpenEhrMediaTypes.StructuredWebTemplate.ShouldBe("application/openehr.wt.structured+json");
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenAcceptXmlAndReturnRepresentation_WhenAnRmResourceIsWritten_ThenTheAnswerIsCanonicalXmlWithItsHeaders(
        string method, string path, string body, string? ifMatch, HttpStatusCode status, string root)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), Body(body), Json, arranged.Headers(ifMatch, ("Prefer", "return=representation"), ("Accept", Xml)));

        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Xml);
        XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull().Name.ShouldBe(V2 + root);
        response.Headers.ETag.ShouldNotBeNull();
        response.Headers.Location.ShouldNotBeNull();
        response.Headers.GetValues("Preference-Applied").ShouldBe(["return=representation"]);
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenAcceptXmlAndReturnMinimal_WhenAnRmResourceIsWritten_ThenThereIsNoBody(
        string method, string path, string body, string? ifMatch, HttpStatusCode status, string root)
    {
        _ = root;
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), Body(body), Json, arranged.Headers(ifMatch, ("Prefer", "return=minimal"), ("Accept", Xml)));

        response.StatusCode.ShouldBe(status == HttpStatusCode.OK ? HttpStatusCode.NoContent : status, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.ETag.ShouldNotBeNull();
    }

    // Prefer: return=identifier answers {"uid": ...} as JSON only, so an Accept without JSON is refused before anything is
    // read, checked or written.
    [Theory]
    [MemberData(nameof(IdentifierWrites))]
    public async Task GivenReturnIdentifierAndAnAcceptWithoutJson_WhenAnRmResourceIsWritten_Then406AndNothingIsSent(
        string method, string uri, string body, string? ifMatch)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();
        List<(string, string)> headers = [("Prefer", "return=identifier"), ("Accept", Xml)];
        if (ifMatch is not null)
        {
            headers.Add(("If-Match", ifMatch));
        }

        using HttpResponseMessage response = await SendAsync(client, method, uri, Body(body), Json, [.. headers]);

        (await response.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(IdentifierNotAcceptable);
        requests.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenReturnIdentifierAndAnAcceptThatAllowsJson_WhenAnRmResourceIsWritten_ThenTheIdentifierIsJson(
        string method, string path, string body, string? ifMatch, HttpStatusCode status, string root)
    {
        _ = root;
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), Body(body), Json, arranged.Headers(ifMatch, ("Prefer", "return=identifier"), ("Accept", "application/xml, application/json;q=0.1")));

        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Json);
        using JsonDocument identifier = await response.ReadJsonAsync();
        identifier.RootElement.GetProperty("uid").GetString().ShouldNotBeNullOrEmpty();
    }

    // Each XML write with each namespace and with and without a charset parameter.
    public static TheoryData<string, string, string, string?, OpenEhrXmlNamespace, string> XmlWritesInEachNamespace()
    {
        TheoryData<string, string, string, string?, OpenEhrXmlNamespace, string> data = new();
        foreach ((string method, string path, string body, string? ifMatch) in XmlWriteRows)
        {
            data.Add(method, path, body, ifMatch, OpenEhrXmlNamespace.V2, Xml);
            data.Add(method, path, body, ifMatch, OpenEhrXmlNamespace.V1, "application/xml; charset=utf-8");
        }

        return data;
    }

    // The body is read by its Content-Type, the answer chosen by Accept: an XML body without Accept is answered in JSON.
    [Theory]
    [MemberData(nameof(XmlWritesInEachNamespace))]
    public async Task GivenACanonicalXmlBodyInEitherNamespace_WhenWritten_ThenItIsReadAsItsJsonEquivalentIs(
        string method, string path, string body, string? ifMatch, OpenEhrXmlNamespace ns, string contentType)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged viaJson = await ArrangeAsync(client);
        Arranged viaXml = await ArrangeAsync(client, subjectId: "xml-subject-2");

        using HttpResponseMessage fromJson = await SendAsync(
            client, method, viaJson.Uri(path), Body(body), Json, viaJson.Headers(ifMatch, ("Prefer", "return=representation")));
        using HttpResponseMessage fromXml = await SendAsync(
            client, method, viaXml.Uri(path), XmlOf(body, ns), contentType, viaXml.Headers(ifMatch, ("Prefer", "return=representation")));

        fromXml.StatusCode.ShouldBe(fromJson.StatusCode, await fromXml.Content.ReadAsStringAsync());
        fromXml.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Json);
        Comparable(await fromXml.Content.ReadAsStringAsync()).ShouldBe(Comparable(await fromJson.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task GivenACanonicalXmlEhrStatus_WhenAnEhrIsCreatedWithIt_ThenItIsTheEhrsStatus()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage create = await SendAsync(
            client, "POST", $"{Base}/ehr", XmlOf("subject", OpenEhrXmlNamespace.V1), Xml, ("Prefer", "return=identifier"));
        using HttpResponseMessage bySubject = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr?subject_id={SubjectId}&subject_namespace=examples");

        create.StatusCode.ShouldBe(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        bySubject.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument found = await bySubject.ReadJsonAsync();
        found.RootElement.GetProperty("ehr_id").GetProperty("value").GetString().ShouldBe(create.ETagUid());
    }

    [Fact]
    public async Task GivenAnEmptyXmlBody_WhenAnEhrIsCreated_ThenTheDefaultStatusIsUsed()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await SendAsync(client, "POST", $"{Base}/ehr", string.Empty, Xml, ("Prefer", "return=identifier"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }


    // Each body that is not canonical XML, sent to each XML write.
    public static TheoryData<string, string, string, string?, string> NotCanonicalXmlWrites()
    {
        TheoryData<string, string, string, string?, string> data = new();
        foreach ((string method, string uri, string rmType, string? ifMatch) in UnarrangedXmlWriteRows)
        {
            foreach (string body in NotCanonicalXmlBodies)
            {
                data.Add(method, uri, rmType, ifMatch, body);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(NotCanonicalXmlWrites))]
    public async Task GivenABodyThatIsNotCanonicalXml_WhenWrittenAsXml_Then400WithAFixedMessageAndNothingIsSent(
        string method, string uri, string rmType, string? ifMatch, string body)
    {
        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = ifMatch is null
            ? await SendAsync(client, method, uri, body, Xml)
            : await SendAsync(client, method, uri, body, Xml, ("If-Match", ifMatch));

        string text = await response.Content.ReadAsStringAsync();
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([$"The request body is not canonical XML for a {rmType}."]);
        text.ShouldNotContain(Secret);
        requests.ShouldBeEmpty();
    }

    // The body's root must be the RM type's canonical element in an openEHR namespace: a document of any other root, or of
    // none, is not canonical XML for it, however well its content would otherwise read as that type.
    public static TheoryData<string, string, string, string?, string, bool> WrongRootXmlWrites()
    {
        TheoryData<string, string, string, string?, string, bool> data = new();
        string[] roots = ["ehr", "ehr_status", "composition", "contribution", "EHR_STATUS", "COMPOSITION"];
        foreach ((string method, string uri, string rmType, string? ifMatch) in UnarrangedXmlWriteRows.Where(row => row.RmType != "CONTRIBUTION"))
        {
            string canonical = CanonicalRoot(rmType);
            foreach (string root in roots.Where(root => root != canonical))
            {
                data.Add(method, uri, rmType, ifMatch, root, false);
            }

            data.Add(method, uri, rmType, ifMatch, canonical, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(WrongRootXmlWrites))]
    public async Task GivenABodyWhoseRootIsNotTheRmTypesInAnOpenEhrNamespace_WhenWrittenAsXml_Then400WithAFixedMessageAndNothingIsSent(
        string method, string uri, string rmType, string? ifMatch, string root, bool unqualified)
    {
        XDocument document = XDocument.Parse(XmlOf(rmType == "COMPOSITION" ? "composition" : "status", OpenEhrXmlNamespace.V2));
        if (unqualified)
        {
            // Moving every element out of its namespace, and dropping the declarations, puts the whole document in none.
            foreach (XElement element in document.Root.ShouldNotBeNull().DescendantsAndSelf().ToList())
            {
                element.Attribute("xmlns")?.Remove();
                element.Name = XName.Get(element.Name.LocalName);
            }
        }
        else
        {
            document.Root.ShouldNotBeNull().Name = V2 + root;
        }

        string body = document.ToString(SaveOptions.DisableFormatting);
        if (unqualified)
        {
            body.ShouldNotContain(OpenEhrXml.V2NamespaceUri);
        }

        ConcurrentQueue<object> requests = new();
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => RecordingMediator.Register(builder, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = ifMatch is null
            ? await SendAsync(client, method, uri, body, Xml)
            : await SendAsync(client, method, uri, body, Xml, ("If-Match", ifMatch));

        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([$"The request body is not canonical XML for a {rmType}."]);
        requests.ShouldBeEmpty();
    }

    private static string CanonicalRoot(string rmType) => rmType == "COMPOSITION" ? "composition" : "ehr_status";

    // A NewContribution envelope is not an RM type; its canonical XML form is read by the contribution endpoint's own reader.
    [Fact]
    public async Task GivenAnXmlBody_WhenAContributionIsPosted_ThenItIsCommittedAndAnotherContentTypeIs415()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage xml = await SendAsync(
            client, "POST", arranged.Uri("ehr/{ehr}/contribution"), XmlOf("contribution", OpenEhrXmlNamespace.V2), Xml, ("Prefer", "return=identifier"));
        using HttpResponseMessage text = await SendAsync(client, "POST", arranged.Uri("ehr/{ehr}/contribution"), Body("contribution"), "text/plain");

        xml.StatusCode.ShouldBe(HttpStatusCode.Created, await xml.Content.ReadAsStringAsync());
        using JsonDocument identifier = await xml.ReadJsonAsync();
        identifier.RootElement.GetProperty("uid").GetString().ShouldBe(xml.ETagUid());
        (await text.ShouldBeOpenEhrErrorAsync(415)).ShouldBe(
            "The request content type is not supported; this resource consumes application/json, application/xml, application/openehr.wt.flat+json, application/openehr.wt.structured+json.");
    }

    [Fact]
    public async Task GivenTheDefaultCompatibility_WhenAnEhrIsReadAsXml_ThenItsStatusIsAReferenceAndItHasNoEhrAccess()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri("ehr/{ehr}"), null, Header("Accept", Xml));

        XElement ehr = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull();
        XElement status = ehr.Element(V2 + "ehr_status").ShouldNotBeNull();
        status.Element(V2 + "id").ShouldNotBeNull().Element(V2 + "value").ShouldNotBeNull().Value.ShouldBe(arranged.StatusUid);
        status.Element(V2 + "type").ShouldNotBeNull().Value.ShouldBe("EHR_STATUS");
        status.Element(V2 + "uid").ShouldBeNull();
        ehr.Element(V2 + "ehr_access").ShouldBeNull();
        ehr.Element(V2 + "ehr_id").ShouldNotBeNull().Element(V2 + "value").ShouldNotBeNull().Value.ShouldBe(arranged.EhrId);
    }

    [Theory]
    [InlineData("GET", "ehr/{ehr}", null)]
    [InlineData("POST", "ehr", "return=representation")]
    [InlineData("PUT", "ehr/{new}", "return=representation")]
    public async Task GivenEmbedEhrStatusInEhr_WhenAnEhrIsAnsweredAsXml_ThenItsStatusIsTheCurrentEhrStatusAndItHasNoEhrAccess(string method, string path, string? prefer)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr", "true");
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = prefer is null
            ? await SendAsync(client, method, arranged.Uri(path), null, Json, ("Accept", Xml))
            : await SendAsync(client, method, arranged.Uri(path), null, Json, ("Accept", Xml), ("Prefer", prefer));
        string ehrId = method == "GET" ? arranged.EhrId : response.ETagUid();
        using HttpResponseMessage current = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status", null, Header("Accept", Xml));

        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Xml);
        XElement ehr = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull();
        XElement expected = XDocument.Parse(await current.Content.ReadAsStringAsync()).Root.ShouldNotBeNull();
        XElement status = ehr.Element(V2 + "ehr_status").ShouldNotBeNull();
        // The embedded status keeps the reference's place in the XSD sequence.
        ehr.Elements().Select(element => element.Name.LocalName).ShouldBe(["system_id", "ehr_id", "time_created", "ehr_status"]);
        status.Attribute(Xsi + "type").ShouldNotBeNull().Value.ShouldBe("EHR_STATUS");
        status.Attribute("archetype_node_id").ShouldNotBeNull().Value.ShouldBe(expected.Attribute("archetype_node_id").ShouldNotBeNull().Value);
        status.Nodes().Select(node => node.ToString()).ShouldBe(expected.Nodes().Select(node => node.ToString()));
        OpenEhrXml.Deserialize<EhrStatus>(new XDocument(new XElement(V2 + "ehr_status", status.Attributes(), status.Nodes())).ToString()).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheV1CanonicalXmlNamespace_WhenResourcesAreReadAsXml_ThenTheyAreInTheV1NamespaceAndV2InputIsStillRead()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:CanonicalXmlNamespace", "V1");
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage composition = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri("ehr/{ehr}/composition/{composition}"), null, Header("Accept", Xml));
        using HttpResponseMessage updated = await SendAsync(
            client, "PUT", arranged.Uri("ehr/{ehr}/ehr_status"), XmlOf("status", OpenEhrXmlNamespace.V2), Xml,
            ("If-Match", $"\"{arranged.StatusUid}\""), ("Prefer", "return=representation"), ("Accept", Xml));

        string text = await composition.Content.ReadAsStringAsync();
        XDocument.Parse(text).Root.ShouldNotBeNull().Name.ShouldBe(V1 + "composition");
        text.ShouldNotContain(OpenEhrXml.V2NamespaceUri);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        XDocument.Parse(await updated.Content.ReadAsStringAsync()).Root.ShouldNotBeNull().Name.ShouldBe(V1 + "ehr_status");
    }

    [Theory]
    [MemberData(nameof(InexpressibleReads))]
    public async Task GivenTextXmlCannotCarry_WhenItIsReadAcceptingOnlyXml_ThenTheAnswerIsAFixed406WithoutVersionHeaders(string path, bool embed)
    {
        await using OpenEhrFactory factory = Inexpressible(embed);
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeInexpressibleAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri(path), null, Header("Accept", Xml));

        string message = await response.ShouldBeOpenEhrErrorAsync(406);
        message.ShouldBe(NotXmlExpressible);
        response.Headers.ETag.ShouldBeNull();
        response.Content.Headers.LastModified.ShouldBeNull();
        response.Headers.Vary.ShouldBe(["Accept"]);
    }

    [Theory]
    [MemberData(nameof(InexpressibleReads))]
    public async Task GivenTextXmlCannotCarry_WhenItIsReadPreferringXmlButAcceptingJson_ThenItIsAnsweredAsCanonicalJson(string path, bool embed)
    {
        await using OpenEhrFactory factory = Inexpressible(embed);
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeInexpressibleAsync(client);

        foreach (string accept in new[] { "application/xml, application/json;q=0.5", "application/xml, */*" })
        {
            using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri(path), null, Header("Accept", accept));

            string body = await response.Content.ReadAsStringAsync();
            response.StatusCode.ShouldBe(HttpStatusCode.OK, body);
            response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Json);
            body.ShouldContain(NulSubjectJson);
            response.Headers.Vary.ShouldBe(["Accept"]);
            if (path != "ehr/{ehr}")
            {
                response.ETagUid().ShouldBe(arranged.StatusUid);
            }
        }
    }

    [Theory]
    [MemberData(nameof(InexpressibleWrites))]
    public async Task GivenTextXmlCannotCarry_WhenAWriteAcceptingOnlyXmlAsksForTheRepresentation_ThenTheCommittedWriteIsAnsweredMinimal(
        string method, string path, string body, string? ifMatch, HttpStatusCode minimal, bool embed, string history, int versions)
    {
        await using OpenEhrFactory factory = Inexpressible(embed);
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), InexpressibleBody(body), Json,
            arranged.Headers(ifMatch, ("Accept", Xml), ("Prefer", "return=representation")));

        response.StatusCode.ShouldBe(minimal, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Headers.Contains("Preference-Applied").ShouldBeFalse();
        response.Headers.Location.ShouldNotBeNull();
        response.Content.Headers.LastModified.ShouldNotBeNull();
        string written = response.ETagUid();
        using HttpResponseMessage current = await client.SendJsonAsync(HttpMethod.Get, response.Headers.Location.ToString(), null, Header("Accept", Json));
        string stored = await current.Content.ReadAsStringAsync();
        current.StatusCode.ShouldBe(HttpStatusCode.OK, stored);
        stored.ShouldContain(body == "status" ? NulSubjectJson : NulNameJson);
        // The written version's uid, or the EHR's id: the EHR read has no ETag.
        stored.ShouldContain($"\"{written}\"");
        string historyPath = history.Contains("{written-object}", StringComparison.Ordinal)
            ? history.Replace("{written-object}", ObjectIdOf(written), StringComparison.Ordinal)
            : history.Replace("{written}", written, StringComparison.Ordinal);
        using HttpResponseMessage revisions = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri(historyPath));
        using JsonDocument revisionsJson = await revisions.ReadJsonAsync();
        revisionsJson.RootElement.GetProperty("items").GetArrayLength().ShouldBe(versions);
    }

    [Theory]
    [MemberData(nameof(InexpressibleRepresentations))]
    public async Task GivenTextXmlCannotCarry_WhenAWritePreferringXmlButAcceptingJsonAsksForTheRepresentation_ThenItIsAnsweredAsCanonicalJson(
        string method, string path, string body, string? ifMatch, HttpStatusCode representation, bool embed)
    {
        await using OpenEhrFactory factory = Inexpressible(embed);
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), InexpressibleBody(body), Json,
            arranged.Headers(ifMatch, ("Accept", "application/xml, application/json;q=0.5"), ("Prefer", "return=representation")));

        string text = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(representation, text);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Json);
        text.ShouldContain(body == "status" ? NulSubjectJson : NulNameJson);
        response.Headers.GetValues("Preference-Applied").ShouldBe(["return=representation"]);
    }

    // A lone surrogate cannot be admitted as canonical JSON, so a stored one is stood in for by the Application's answer. Canonical
    // JSON cannot carry it either (OpenEhrJson refuses to write it), so these requests accept only XML.
    [Fact]
    public async Task GivenALoneSurrogateInStoredContent_WhenItIsReadOrWrittenAcceptingOnlyXml_ThenTheReadIs406AndTheWriteIsMinimal()
    {
        ConcurrentQueue<object> requests = new();
        EhrStatus status = OpenEhrJson.Deserialize<EhrStatus>(EhrStatuses.Anonymous());
        status.Name = new DvText { Value = "lone \uD800 surrogate" };
        ObjectVersionId uid = ObjectVersionId.Parse($"{VersionedObjectUid}::{SystemId}::2");
        OpenEhrResult<VersionView> answer = new VersionView(uid, null, Guid.NewGuid(), new AuditDetails(), "532", DateTimeOffset.UnixEpoch, status);
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => CannedMediator.Register(builder, answer, requests));
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage read = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{EhrId}/ehr_status", null, Header("Accept", Xml));
        using HttpResponseMessage written = await SendAsync(
            client, "PUT", $"{Base}/ehr/{EhrId}/ehr_status", EhrStatuses.Anonymous(), Json,
            ("If-Match", $"\"{VersionedObjectUid}::{SystemId}::1\""), ("Accept", Xml), ("Prefer", "return=representation"));

        (await read.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(NotXmlExpressible);
        read.Headers.ETag.ShouldBeNull();
        written.StatusCode.ShouldBe(HttpStatusCode.NoContent, await written.Content.ReadAsStringAsync());
        written.Headers.Contains("Preference-Applied").ShouldBeFalse();
        written.ETagUid().ShouldBe(uid.ToString());
        written.Headers.Location.ShouldNotBeNull();
        requests.Count.ShouldBe(2);
    }

    // The openEHR CNF Robot keywords (vendor/openehr-cnf-robot, ehr_keywords.robot and composition_keywords.robot) read
    // canonical XML answers with unprefixed paths. Robot Framework's XML library (4.0.3, the suite's pin) strips namespaces
    // from element names when it parses ("Handling XML namespaces"), so those paths select the default-namespace output;
    // the namespaced document itself would not match them.
    [Fact]
    public async Task GivenTheCnfRobotXmlKeywords_WhenTheirUnprefixedPathsAreEvaluatedOverTheV2Answers_ThenEachSelectsTheExpectedValue()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr", "true");
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        XElement ehr = await ReadXmlAsync(client, arranged.Uri("ehr/{ehr}"));
        XElement composition = await ReadXmlAsync(client, arranged.Uri("ehr/{ehr}/composition/{composition}"));
        XElement versioned = await ReadXmlAsync(client, arranged.Uri("ehr/{ehr}/versioned_composition/{object}"));

        // ehr_keywords.robot, "extract ... from response (XML)".
        RobotText(ehr, "ehr_id/value").ShouldBe(arranged.EhrId);
        RobotText(ehr, "ehr_status/uid/value").ShouldBe(arranged.StatusUid);
        RobotText(ehr, "system_id/value").ShouldBe(SystemId);

        // composition_keywords.robot, CANONICAL_XML.
        RobotText(composition, "uid/value").ShouldBe(arranged.CompositionUid);
        RobotText(composition, "archetype_details/template_id/value").ShouldBe(TemplateId);
        RobotText(composition, "composer/name").ShouldBe("Dr. House");
        RobotText(composition, "context/setting/value").ShouldBe("primary medical care");

        // composition_keywords.robot, "check content of versioned composition (XML)".
        RobotText(versioned, "uid/value").ShouldBe(ObjectIdOf(arranged.CompositionUid));
        RobotText(versioned, "owner_id/id/value").ShouldBe(arranged.EhrId);

        ehr.XPathSelectElement("ehr_id/value").ShouldBeNull();
        composition.XPathSelectElement("uid/value").ShouldBeNull();
    }

    // The representation of an RM answer depends on Accept, so a shared cache must not answer one Accept with the variant
    // stored for another (RFC 9110, section 12.5.5).
    [Theory]
    [MemberData(nameof(RmReads))]
    public async Task GivenAnRmResourceRead_WhenAnsweredInEitherRepresentation_ThenItVariesByAccept(string path, string root, string rmType)
    {
        _ = (root, rmType);
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage json = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri(path));
        using HttpResponseMessage xml = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri(path), null, Header("Accept", Xml));

        json.StatusCode.ShouldBe(HttpStatusCode.OK, await json.Content.ReadAsStringAsync());
        xml.StatusCode.ShouldBe(HttpStatusCode.OK, await xml.Content.ReadAsStringAsync());
        json.Headers.Vary.ShouldBe(["Accept"]);
        xml.Headers.Vary.ShouldBe(["Accept"]);
    }

    [Theory]
    [MemberData(nameof(RmWrites))]
    public async Task GivenAnRmWrite_WhenAnsweredWithARepresentation_ThenItVariesByAccept(
        string method, string path, string body, string? ifMatch, HttpStatusCode status, string root)
    {
        _ = root;
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await SendAsync(
            client, method, arranged.Uri(path), Body(body), Json, arranged.Headers(ifMatch, ("Prefer", "return=representation"), ("Accept", Xml)));

        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        response.Headers.Vary.ShouldBe(["Accept"]);
    }

    [Fact]
    public async Task GivenANegotiationError_WhenAnRmRouteAnswersIt_ThenItVariesByAccept()
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage notAcceptable = await client.SendJsonAsync(
            HttpMethod.Get, arranged.Uri("ehr/{ehr}/ehr_status"), null, Header("Accept", "text/plain"));
        using HttpResponseMessage unsupported = await SendAsync(
            client, "POST", arranged.Uri("ehr/{ehr}/contribution"), Body("contribution"), "text/plain");

        (await notAcceptable.ShouldBeOpenEhrErrorAsync(406)).ShouldBe(
            "The requested media type is not supported; this resource produces application/json, application/xml, application/openehr.wt.flat+json, application/openehr.wt.structured+json.");
        notAcceptable.Headers.Vary.ShouldBe(["Accept"]);
        await unsupported.ShouldBeOpenEhrErrorAsync(415);
        unsupported.Headers.Vary.ShouldBe(["Accept"]);
    }

    // A route with one representation answers every acceptable Accept alike, so it does not vary by it.
    [Theory]
    [InlineData("definition/template/adl1.4", Json)]
    [InlineData("definition/template/adl1.4", "*/*")]
    public async Task GivenASingleRepresentationRoute_WhenAnswered_ThenItDoesNotVaryByAccept(string path, string accept)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/{path}", null, Header("Accept", accept));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Headers.Vary.ShouldBeEmpty();
    }

    // A Vary set earlier in the pipeline keeps its tokens, and Accept is named once at most (any case; "*" already covers it).
    [Theory]
    [InlineData("Origin", new[] { "Origin", "Accept" })]
    [InlineData("Origin, accept", new[] { "Origin", "accept" })]
    [InlineData("ACCEPT", new[] { "ACCEPT" })]
    [InlineData("*", new[] { "*" })]
    public async Task GivenAnEarlierVary_WhenAnRmResourceIsRead_ThenItsTokensAreKeptAndAcceptIsNotRepeated(string earlier, string[] expected)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo()
            .WithServices(services => services.AddSingleton<IStartupFilter>(new VaryStartupFilter(earlier)));
        using HttpClient client = factory.CreateClient();
        Arranged arranged = await ArrangeAsync(client);

        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, arranged.Uri("ehr/{ehr}"), null, Header("Accept", Xml));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Headers.Vary.ShouldBe(expected);
    }

    private static async Task<XElement> ReadXmlAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage response = await client.SendJsonAsync(HttpMethod.Get, uri, null, Header("Accept", Xml));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        return XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull();
    }

    // Robot Framework XML's default parse: every element and attribute name loses its namespace.
    private static string RobotText(XElement root, string path) =>
        Stripped(root).XPathSelectElement(path).ShouldNotBeNull(path).Value;

    private static XElement Stripped(XElement element) => new(
        element.Name.LocalName,
        element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).Select(attribute => new XAttribute(attribute.Name.LocalName, attribute.Value)),
        element.Nodes().Select(node => node is XElement child ? Stripped(child) : node));

    // Creates an EHR for the subject, uploads the evaluation template (once, with the first subject) and commits one
    // evaluation to it.
    private static async Task<Arranged> ArrangeAsync(HttpClient client, string subjectId = SubjectId)
    {
        using HttpResponseMessage ehr = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr", EhrStatuses.WithSubject(subjectId), Header("Prefer", "return=identifier"));
        ehr.StatusCode.ShouldBe(HttpStatusCode.Created, await ehr.Content.ReadAsStringAsync());
        string ehrId = ehr.ETagUid();
        using (HttpResponseMessage templates = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/definition/template/adl1.4"))
        {
            if (!(await templates.Content.ReadAsStringAsync()).Contains(TemplateId, StringComparison.Ordinal))
            {
                await client.UploadEvaluationTemplateAsync();
            }
        }

        string compositionUid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");
        using JsonDocument statusJson = await status.ReadJsonAsync();
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(compositionUid)}/version/{compositionUid}");
        using JsonDocument versionJson = await version.ReadJsonAsync();

        return new Arranged(
            ehrId,
            statusJson.RootElement.GetProperty("uid").GetProperty("value").GetString()!,
            compositionUid,
            versionJson.RootElement.GetProperty("contribution").GetProperty("id").GetProperty("value").GetString()!);
    }

    private static OpenEhrFactory Inexpressible(bool embed) =>
        embed ? OpenEhrFactory.LocalDemo().WithSetting("OpenEhr:Api:Compatibility:EmbedEhrStatusInEhr", "true") : OpenEhrFactory.LocalDemo();

    // An EHR whose EHR_STATUS subject has text XML cannot carry; it has no composition or contribution.
    private static async Task<Arranged> ArrangeInexpressibleAsync(HttpClient client)
    {
        using HttpResponseMessage ehr = await client.SendJsonAsync(
            HttpMethod.Post, $"{Base}/ehr", InexpressibleBody("status"), Header("Prefer", "return=identifier"));
        ehr.StatusCode.ShouldBe(HttpStatusCode.Created, await ehr.Content.ReadAsStringAsync());
        string ehrId = ehr.ETagUid();
        using HttpResponseMessage status = await client.SendJsonAsync(HttpMethod.Get, $"{Base}/ehr/{ehrId}/ehr_status");

        return new Arranged(ehrId, status.ETagUid(), string.Empty, string.Empty);
    }

    // Canonical JSON bodies with U+0000 in a string: the EHR_STATUS subject's id or the COMPOSITION's name.
    private static string InexpressibleBody(string key) => key switch
    {
        "status" => EhrStatuses.WithSubject(NulSubjectJson),
        "composition" => Compositions.Evaluation.Replace("\"C_Minimal\"", $"\"{NulNameJson}\"", StringComparison.Ordinal),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    private static string? Body(string key) => key switch
    {
        "" => null,
        "status" => EhrStatuses.Anonymous(isModifiable: false),
        "subject" => EhrStatuses.WithSubject(SubjectId),
        "composition" => Compositions.Evaluation,
        "revised" => Compositions.EvaluationRevised,
        "contribution" => Contributions.Body([Contributions.Create(Compositions.Evaluation)]),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    private static string XmlOf(string key, OpenEhrXmlNamespace ns) => key switch
    {
        "status" or "subject" => OpenEhrXml.Serialize(OpenEhrJson.Deserialize<EhrStatus>(Body(key)!), ns),
        "composition" or "revised" => OpenEhrXml.Serialize(OpenEhrJson.Deserialize<Composition>(Body(key)!), ns),
        "contribution" => Contributions.Xml(Body(key)!, ns),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };

    private static object FromJson(string json, string rmType) => rmType switch
    {
        "EHR" => OpenEhrJson.Deserialize<Ehr>(json),
        "EHR_STATUS" => OpenEhrJson.Deserialize<EhrStatus>(json),
        "COMPOSITION" => OpenEhrJson.Deserialize<Composition>(json),
        "VERSIONED_EHR_STATUS" => OpenEhrJson.Deserialize<VersionedEhrStatus>(json),
        "VERSIONED_COMPOSITION" => OpenEhrJson.Deserialize<VersionedComposition>(json),
        "REVISION_HISTORY" => OpenEhrJson.Deserialize<RevisionHistory>(json),
        "ORIGINAL_VERSION<EHR_STATUS>" => OpenEhrJson.Deserialize<OriginalVersion<EhrStatus>>(json),
        "ORIGINAL_VERSION<COMPOSITION>" => OpenEhrJson.Deserialize<OriginalVersion<Composition>>(json),
        "CONTRIBUTION" => OpenEhrJson.Deserialize<Contribution>(json),
        _ => throw new ArgumentOutOfRangeException(nameof(rmType), rmType, null),
    };

    // A written resource without what differs between two writes of the same body: ids, uids and times.
    private static string Comparable(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            WriteComparable(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteComparable(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name is "uid" or "ehr_id" or "ehr_status" or "time_created" or "subject")
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);
                    WriteComparable(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteComparable(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string method, string uri, string? body, string contentType, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType).ShouldBeTrue();
        }

        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue(name);
        }

        return await client.SendAsync(request);
    }

    private sealed record Arranged(string EhrId, string StatusUid, string CompositionUid, string ContributionUid)
    {
        private readonly string newEhrId = Guid.NewGuid().ToString("D");

        public string Uri(string path) => $"{Base}/" + path
            .Replace("{ehr}", EhrId, StringComparison.Ordinal)
            .Replace("{new}", newEhrId, StringComparison.Ordinal)
            .Replace("{status}", StatusUid, StringComparison.Ordinal)
            .Replace("{composition}", CompositionUid, StringComparison.Ordinal)
            .Replace("{object}", CompositionUid.Length == 0 ? "{object}" : ObjectIdOf(CompositionUid), StringComparison.Ordinal)
            .Replace("{contribution}", ContributionUid, StringComparison.Ordinal);

        public (string Name, string Value)[] Headers(string? ifMatch, params (string Name, string Value)[] headers) =>
            ifMatch is null ? headers : [.. headers, ("If-Match", $"\"{Uri(ifMatch)[(Base.Length + 1)..]}\"")];
    }

    // Sets Vary before the rest of the pipeline runs, as a CORS or compression middleware would.
    private sealed class VaryStartupFilter(string vary) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Response.Headers.Vary = vary;

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
