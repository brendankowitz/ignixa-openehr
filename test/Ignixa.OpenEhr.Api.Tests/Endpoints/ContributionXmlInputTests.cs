// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Api.Tests.Endpoints.OpenEhrRequests;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// <c>POST /ehr/{ehr_id}/contribution</c> with a canonical XML NewContribution body: the envelope as a <c>contribution</c>
/// element in either openEHR namespace, each member an element of its name, read as its canonical JSON form is.
/// </summary>
public sealed class ContributionXmlInputTests
{
    private const string Base = SingleTenantBase;
    private const string Xml = "application/xml";
    private const string Commit = "2026-04-01T09:00:00.250+00:00";
    private const string ContributionUid = "0826851c-c4c2-4d61-92b9-410fb8275ff0";
    private const string Secret = "Zq7Secret";
    private const string NotCanonical = "The request body is not canonical XML for a CONTRIBUTION.";
    private const string V2 = OpenEhrXml.V2NamespaceUri;
    private const string V1 = OpenEhrXml.V1NamespaceUri;
    private const string XsiUri = "http://www.w3.org/2001/XMLSchema-instance";
    private const string Envelope = $"<contribution xmlns=\"{V2}\" xmlns:xsi=\"{XsiUri}\">";

    private static readonly XNamespace Rm = V2;
    private static readonly XNamespace Xsi = XsiUri;

    private readonly ManualClock _clock = new(At(Commit));
    private readonly ConcurrentQueue<object> _requests = new();

    [Theory]
    [InlineData(OpenEhrXmlNamespace.V2, Xml)]
    [InlineData(OpenEhrXmlNamespace.V1, "application/xml; charset=utf-8")]
    public async Task GivenANewContributionAsCanonicalXmlInEitherNamespace_WhenPosted_ThenItIsCommittedWithItsAudits(OpenEhrXmlNamespace ns, string contentType)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation, Contributions.Audit("249", "Dr. Version", "first commit", "other-system.example"))],
            Contributions.Audit("249", "Dr. Envelope", "the envelope", "1.2.840.10003"),
            uid: ContributionUid);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, Contributions.Xml(body, ns), contentType, ("Prefer", "return=representation"));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        response.ETagUid().ShouldBe(ContributionUid);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"{Base}/ehr/{ehrId}/contribution/{ContributionUid}");
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/json");
        using JsonDocument contribution = JsonDocument.Parse(created);
        JsonElement audit = contribution.RootElement.GetProperty("audit");
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe("Dr. Envelope");
        audit.GetProperty("description").GetProperty("value").GetString().ShouldBe("the envelope");
        audit.GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
        string versionUid = contribution.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        using JsonDocument stored = await ShouldBeVersionAsync(version, "249", "Dr. Version", "first commit", "532");
        stored.RootElement.GetProperty("data").GetProperty("_type").GetString().ShouldBe("COMPOSITION");
    }

    [Fact]
    public async Task GivenAnXmlContributionUpdatingAComposition_WhenPosted_ThenTheNextVersionIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        _clock.Now = At(Commit).AddMinutes(-30);
        string compositionUid = await client.CreateCompositionAsync(ehrId, Compositions.Evaluation);
        _clock.Now = At(Commit);
        string body = Contributions.Body([Contributions.Update(Compositions.EvaluationRevised, compositionUid)]);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, Contributions.Xml(body), Xml, ("Prefer", "return=identifier"));
        using HttpResponseMessage version = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(compositionUid)}/version");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using JsonDocument identifier = await response.ReadJsonAsync();
        identifier.RootElement.GetProperty("uid").GetString().ShouldBe(response.ETagUid());
        using JsonDocument stored = await ShouldBeVersionAsync(version, "251", Contributions.Committer, description: null, "532");
        stored.RootElement.GetProperty("uid").GetProperty("value").GetString().ShouldBe($"{ObjectIdOf(compositionUid)}::ignixa-openehr::2");
        stored.RootElement.GetProperty("contribution").GetProperty("id").GetProperty("value").GetString().ShouldBe(response.ETagUid());
    }

    // The CNF contribution fixture, written as XML in the namespace the conformance fixtures use: its ORIGINAL_VERSION's
    // client uid and contribution are read for their form, then not kept.
    [Fact]
    public async Task GivenTheCnfContributionAsV1Xml_WhenPosted_ThenItIsCommittedWithoutTheClientIds()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Cnf("minimal_evaluation");
        JsonNode version = JsonNode.Parse(body)!["versions"]![0]!;
        string clientContribution = version["contribution"]!["id"]!["value"]!.GetValue<string>();
        string clientVersion = version["uid"]!["value"]!.GetValue<string>();
        string xml = Contributions.Xml(body, OpenEhrXmlNamespace.V1);
        xml.ShouldContain(clientContribution);
        xml.ShouldContain(clientVersion);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml, ("Prefer", "return=representation"));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        response.ETagUid().ShouldNotBe(clientContribution);
        created.ShouldNotContain(clientContribution);
        created.ShouldNotContain(ObjectIdOf(clientVersion));
        using JsonDocument contribution = JsonDocument.Parse(created);
        string versionUid = contribution.RootElement.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("id").GetProperty("value").GetString()!;
        using HttpResponseMessage stored = await client.SendJsonAsync(
            HttpMethod.Get, $"{Base}/ehr/{ehrId}/versioned_composition/{ObjectIdOf(versionUid)}/version/{versionUid}");
        (await ShouldBeVersionAsync(stored, "249", "Dr. Yamamoto", description: null, "532")).Dispose();
        (await stored.Content.ReadAsStringAsync()).ShouldNotContain(clientContribution);
    }

    // Element names and xsi:type values are QNames: a prefix bound to the openEHR namespace reads as the default namespace
    // does, wherever it is declared, nested RM objects included.
    [Fact]
    public async Task GivenPrefixedElementsAndQualifiedTypes_WhenPosted_ThenTheyAreReadAsTheirUnprefixedForm()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        JsonObject version = Contributions.Create(Compositions.Evaluation);
        version["_type"] = "UPDATE_VERSION";
        XElement root = Contributions.XmlRoot(Contributions.Body([version], uid: ContributionUid));
        root.DescendantsAndSelf().Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
        foreach (XAttribute type in root.DescendantsAndSelf().Attributes(Xsi + "type").Where(type => !type.Value.Contains(':', StringComparison.Ordinal)))
        {
            type.Value = "oe:" + type.Value;
        }

        root.Add(new XAttribute(XNamespace.Xmlns + "oe", V2), new XAttribute(XNamespace.Xmlns + "i", XsiUri));
        string xml = root.ToString(SaveOptions.DisableFormatting);
        xml.ShouldContain("i:type=\"oe:COMPOSITION\"");

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.ETagUid().ShouldBe(ContributionUid);
    }

    [Fact]
    public async Task GivenAcceptXml_WhenAnXmlContributionIsPostedWithReturnRepresentation_ThenTheAnswerIsTheCanonicalXmlContribution()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string xml = Contributions.Xml(Contributions.Body([Contributions.Create(Compositions.Evaluation)], uid: ContributionUid));

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml, ("Prefer", "return=representation"), ("Accept", Xml));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe(Xml);
        XElement contribution = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root.ShouldNotBeNull();
        contribution.Name.ShouldBe(Rm + "contribution");
        contribution.Element(Rm + "uid").ShouldNotBeNull().Element(Rm + "value").ShouldNotBeNull().Value.ShouldBe(ContributionUid);
        response.Headers.Vary.ShouldBe(["Accept"]);
    }

    // The bound is checked before anything in a version is read: over-bound versions whose content is not canonical, or a
    // document that breaks off after the bound is passed, are answered with the bound.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenMoreVersionsThanTheBound_WhenPostedAsXml_ThenTheBoundIsTheAnswerAndNothingIsCommitted(bool brokenAfterTheBound)
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string invalid = $"<versions><data xsi:type=\"COMPOSITION\"><{Secret}/></data></versions>";
        string body = brokenAfterTheBound
            ? Envelope + string.Concat(Enumerable.Repeat("<versions/>", 4)) + $"<audit><{Secret}"
            : Envelope + string.Concat(Enumerable.Repeat(invalid, 4)) + "<audit/></contribution>";

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, body, Xml);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, "versions has more than 3 items.");
        text.ShouldNotContain(Secret);
        _requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
    }

    // At the bound the envelope is read on: the versions pass and the missing audit is the answer.
    [Fact]
    public async Task GivenAsManyVersionsAsTheBound_WhenPostedAsXml_ThenTheEnvelopeIsReadOn()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxContributionVersions", "3");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostXmlAsync(
            client, ehrId, Envelope + string.Concat(Enumerable.Repeat("<versions/>", 3)) + "</contribution>", Xml);

        await ShouldBeInvalidAsync(response, "audit is required.");
    }

    // Bodies that are not canonical XML for a NewContribution, each with the secret somewhere in it.
    public static TheoryData<string> NotCanonicalBodies => new()
    {
        Envelope + Secret,
        $"<?xml version=\"1.0\"?><!DOCTYPE contribution [<!ENTITY s \"{Secret}\">]>{Envelope}<audit><system_id>&s;</system_id></audit></contribution>",
        $"<composition xmlns=\"{V2}\"><audit><system_id>{Secret}</system_id></audit></composition>",
        $"<contribution xmlns=\"urn:{Secret}\"><audit/></contribution>",
        $"<contribution><audit><system_id>{Secret}</system_id></audit></contribution>",
        $"{Envelope}<{Secret}/><audit/></contribution>",
        $"{Envelope}<audit/><audit><system_id>{Secret}</system_id></audit></contribution>",
        $"{Envelope}<versions><data xsi:type=\"COMPOSITION\"/><data>{Secret}</data></versions><audit/></contribution>",
        $"{Envelope}{Secret}<audit/></contribution>",
        $"{Envelope}<versions>{Secret}</versions><audit/></contribution>",
        $"{Envelope}<audit xmlns:f=\"urn:f\"><f:system_id>{Secret}</f:system_id></audit></contribution>",
        $"<contribution xmlns=\"{V2}\" xmlns:xsi=\"{XsiUri}\" xsi:type=\"{Secret}\"><audit/></contribution>",
        $"<contribution xmlns=\"{V2}\" xmlns:xsi=\"{XsiUri}\" xsi:type=\"COMPOSITION\"><audit><system_id>{Secret}</system_id></audit></contribution>",
        $"{Envelope}<versions xsi:type=\"p:UPDATE_VERSION\"><lifecycle_state>{Secret}</lifecycle_state></versions><audit/></contribution>",
        $"{Envelope}<versions xmlns:f=\"urn:f\" xsi:type=\"f:UPDATE_VERSION\"><lifecycle_state>{Secret}</lifecycle_state></versions><audit/></contribution>",
        $"{Envelope}<versions xmlns:oe=\"{V2}\"><data xsi:type=\"COMPOSITION\"><name xsi:type=\"oe:xs:string\">{Secret}</name></data></versions><audit/></contribution>",
        $"{Envelope}<versions xmlns:oe=\"{V2}\"><data xsi:type=\"oe:COMPOSITION:{Secret}\"/></versions><audit/></contribution>",
        $"{Envelope}<versions><data xsi:type=\":COMPOSITION\"><name>{Secret}</name></data></versions><audit/></contribution>",
        $"{Envelope}<versions><data xsi:type=\"COMPOSITION {Secret}\"/></versions><audit/></contribution>",
        $"{Envelope}<versions xmlns:oe=\"{V2}\" xsi:type=\"oe:oe:UPDATE_VERSION\"><lifecycle_state>{Secret}</lifecycle_state></versions><audit/></contribution>",
        $"{Envelope}<versions><data xsi:type=\"COMPOSITION\"><name xmlns=\"{V1}\"><value>{Secret}</value></name></data></versions><audit/></contribution>",
        $"{Envelope}<versions xmlns:v1=\"{V1}\"><data xsi:type=\"v1:COMPOSITION\"><name><value>{Secret}</value></name></data></versions><audit/></contribution>",
        $"<contribution xmlns=\"{V1}\"><audit xmlns=\"{V2}\"><system_id>{Secret}</system_id></audit></contribution>",
        $"{Envelope}<audit xsi:type=\"{Secret}\"/></contribution>",
        $"{Envelope}<uid xsi:nil=\"true\"/><audit/></contribution>",
        $"{Envelope}<audit secret=\"{Secret}\"/></contribution>",
        $"{Envelope}<audit xmlns:f=\"urn:f\" f:secret=\"{Secret}\"/></contribution>",
        $"{Envelope}<audit><committer xsi:type=\"PARTY_IDENTIFIED\"><{Secret}/></committer></audit></contribution>",
        $"{Envelope}<audit><committer xsi:type=\"PARTY_IDENTIFIED\" xmlns:f=\"urn:f\"><f:name>{Secret}</f:name></committer></audit></contribution>",
        $"{Envelope}<audit><committer xsi:type=\"PARTY_IDENTIFIED\" xmlns:f=\"urn:f\" f:secret=\"{Secret}\"/></audit></contribution>",
        $"{Envelope}<audit><committer xsi:type=\"f:PARTY_IDENTIFIED\" xmlns:f=\"urn:f\"><name>{Secret}</name></committer></audit></contribution>",
        $"{Envelope}<audit><change_type><value>{Secret}</value><value>{Secret}</value></change_type></audit></contribution>",
        $"{Envelope}<uid xsi:type=\"OBJECT_VERSION_ID\"><value>{Secret}::x::1</value></uid><audit/></contribution>",
        $"{Envelope}<audit><system_id><value>{Secret}</value></system_id></audit></contribution>",
        $"{Envelope}<audit><system_id id=\"{Secret}\">x</system_id></audit></contribution>",
        $"{Envelope}<audit><system_id>x</system_id><system_id>{Secret}</system_id></audit></contribution>",
        $"{Envelope}<versions><uid><value>{Secret}::x::1</value></uid></versions><audit/></contribution>",
        $"{Envelope}<versions xsi:type=\"UPDATE_VERSION\"><contribution><id xsi:type=\"HIER_OBJECT_ID\"><value>{Secret}</value></id></contribution></versions><audit/></contribution>",
        $"{Envelope}<audit/></contribution><{Secret}/>",
        "{\"versions\":[],\"audit\":{\"system_id\":\"" + Secret + "\"}}",
        string.Empty,
        " ",
    };

    [Theory]
    [MemberData(nameof(NotCanonicalBodies))]
    public async Task GivenABodyThatIsNotACanonicalXmlContribution_WhenPosted_Then400WithAFixedMessageAndNothingIsCommitted(string body)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, body, Xml);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, NotCanonical);
        text.ShouldNotContain(Secret);
        _requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
    }

    // A DOCTYPE with no entities and no external reference is harmless, but a DTD is refused outright rather than parsed:
    // the same envelope without it is committed, so the DOCTYPE is the only thing the 400 can be about.
    [Fact]
    public async Task GivenAValidContributionWithABareDoctype_WhenPostedAsXml_Then400WithAFixedMessageAndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string xml = Contributions.Xml(Contributions.Body([Contributions.Create(Compositions.Evaluation)]));
        string withDoctype = xml.Insert(xml.IndexOf("<contribution", StringComparison.Ordinal), "<!DOCTYPE contribution>");

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, withDoctype, Xml);

        await ShouldBeInvalidAsync(response, NotCanonical);
        _requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
        using HttpResponseMessage control = await PostXmlAsync(client, ehrId, xml, Xml);
        control.StatusCode.ShouldBe(HttpStatusCode.Created, await control.Content.ReadAsStringAsync());
    }

    // Bytes that are not UTF-8, and a declared encoding that is not supported.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenABodyThatCannotBeDecoded_WhenPostedAsXml_Then400WithAFixedMessage(bool unknownEncoding)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        byte[] body = unknownEncoding
            ? Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"x-{Secret}\"?>{Envelope}<audit/></contribution>")
            : [.. Encoding.UTF8.GetBytes($"{Envelope}<audit><system_id>{Secret}"), 0xFF, 0xFE, .. Encoding.UTF8.GetBytes("</system_id></audit></contribution>")];
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(Xml);

        using HttpResponseMessage response = await client.PostAsync($"{Base}/ehr/{ehrId}/contribution", content);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, NotCanonical);
        text.ShouldNotContain(Secret);
    }

    // The envelope reads the levels its deepest RM value can reach (a commit audit's committer at the fourth level, then the
    // 255 levels the RM reader reads below its root): a version's signature (refused once read) nested to the 259th level is
    // read, one level more is not XML the envelope accepts.
    [Theory]
    [InlineData(259, "versions[0].signature is not supported.")]
    [InlineData(260, NotCanonical)]
    public async Task GivenABodyNestedToTheEnvelopeDepth_WhenPostedAsXml_ThenItIsReadAndOneLevelMoreIsNot(int levels, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        int nested = levels - 3;
        string body = Envelope + "<versions><signature>" + string.Concat(Enumerable.Repeat("<a>", nested)) + string.Concat(Enumerable.Repeat("</a>", nested))
            + "</signature></versions><audit/></contribution>";

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, body, Xml);

        await ShouldBeInvalidAsync(response, error);
    }

    // The RM reader's per-element attribute budget holds anywhere in the body, before anything is read for its meaning.
    [Theory]
    [InlineData(64, "versions[0].signature is not supported.")]
    [InlineData(65, NotCanonical)]
    public async Task GivenAnElementWithAsManyAttributesAsTheBudget_WhenPostedAsXml_ThenItIsReadAndOneMoreIsNot(int attributes, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string many = string.Concat(Enumerable.Range(0, attributes).Select(i => string.Create(CultureInfo.InvariantCulture, $" a{i}=\"1\"")));
        string body = $"{Envelope}<versions><signature><a{many}/></signature></versions><audit/></contribution>";

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, body, Xml);

        await ShouldBeInvalidAsync(response, error);
    }

    // An RM value is re-rooted as a UTF-8 document of its own, escaped no more than the body escapes it: 14 M '>' (56 M
    // characters were each escaped as canonical XML writes it, past the RM reader's 50 MiB default) read as the DV_TEXT they are.
    [Fact]
    public async Task GivenAValueOfCharactersXmlCanEscape_WhenPostedAsXml_ThenItIsReadWithoutGrowingPastTheBody()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "20000000");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation)], Contributions.Audit("249", "Dr. Envelope", "the envelope", systemId: null));
        string xml = Contributions.Xml(body).Replace("the envelope", new string('>', 14_000_000), StringComparison.Ordinal);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    // Text and attribute values read as the body writes them: references, CDATA, a ']]>' only a reference can write, a
    // carriage return only a reference can write (a literal line break is a line feed), and an attribute in single quotes.
    [Fact]
    public async Task GivenValuesWrittenWithReferencesAndCData_WhenPostedAsXml_ThenTheyAreReadAsTheirCharacters()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation)], Contributions.Audit("249", "Dr. Envelope", "the envelope", systemId: null));
        string xml = Contributions.Xml(body).Replace(
            "the envelope", "a]]&gt;b&#xD;c<![CDATA[&<\"]]]]>\t'&#34;&amp;&lt;&#x10000;\r\nd", StringComparison.Ordinal);
        int nodeId = xml.IndexOf("archetype_node_id=\"", StringComparison.Ordinal) + "archetype_node_id=\"".Length;
        int nodeIdEnd = xml.IndexOf('"', nodeId, StringComparison.Ordinal);
        string archetypeNodeId = xml[nodeId..nodeIdEnd];
        xml = string.Concat(
            xml.AsSpan(0, nodeId - "archetype_node_id=\"".Length),
            string.Create(CultureInfo.InvariantCulture, $"archetype_node_id = '&#{(int)archetypeNodeId[0]};{archetypeNodeId[1..]}'"),
            xml.AsSpan(nodeIdEnd + 1));

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml, ("Prefer", "return=representation"));

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        using JsonDocument contribution = JsonDocument.Parse(created);
        contribution.RootElement.GetProperty("audit").GetProperty("description").GetProperty("value").GetString()
            .ShouldBe("a]]>b\rc&<\"]]\t'\"&<\U00010000\nd");
    }

    // A body in another encoding XML readers support is read in that encoding, each RM value staged as UTF-8, and a value
    // whose characters take more bytes in UTF-8 than the body has is read as it is: Latin-1's 'é' is two bytes in UTF-8
    // for one, UTF-16's '中' three for two.
    [Theory]
    [InlineData("ISO-8859-1", '\u00E9')]
    [InlineData("UTF-16", '\u4E2D')]
    public async Task GivenABodyInAnEncodingThatGrowsInUtf8_WhenPostedAsXml_ThenItsValuesAreReadAsTheyAre(string encodingName, char character)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        Encoding encoding = Encoding.GetEncoding(encodingName);
        string description = new(character, 100_000);
        string body = Contributions.Body(
            [Contributions.Create(Compositions.Evaluation)], Contributions.Audit("249", "Dr. Envelope", "the envelope", systemId: null));
        string xml = $"<?xml version=\"1.0\" encoding=\"{encodingName}\"?>"
            + Contributions.Xml(body).Replace("the envelope", description, StringComparison.Ordinal);
        using var content = new ByteArrayContent([.. encoding.GetPreamble(), .. encoding.GetBytes(xml)]);
        content.Headers.ContentType = new MediaTypeHeaderValue(Xml);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution") { Content = content };
        request.Headers.Add("Prefer", "return=representation");

        using HttpResponseMessage response = await client.SendAsync(request);

        string created = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.Created, created);
        using JsonDocument contribution = JsonDocument.Parse(created);
        contribution.RootElement.GetProperty("audit").GetProperty("description").GetProperty("value").GetString().ShouldBe(description);
    }

    // Each failure the canonical JSON envelope names is named for the XML envelope alike, never with the value.
    public static TheoryData<string, string> InvalidEnvelopes => new()
    {
        { "signature", "versions[0].signature is not supported." },
        { "attestations", "versions[0].attestations is not supported." },
        { "uid", "uid is not a contribution uid (a HIER_OBJECT_ID whose value is a UUID)." },
        { "uid-extension", "uid is not a contribution uid (a HIER_OBJECT_ID whose value is a UUID)." },
        { "no-audit", "audit is required." },
        { "audit-system-id", "audit.system_id is not a system id (a UID with no '::' extension)." },
        { "commit-audit-system-id", "versions[1].commit_audit.system_id is not a system id (a UID with no '::' extension)." },
        { "audit-time", "audit.time_committed is not an ISO 8601 date-time." },
        { "commit-audit-time", "versions[1].commit_audit.time_committed is not an ISO 8601 date-time." },
        { "original-uid", "versions[0].uid is not a well-formed OBJECT_VERSION_ID." },
        { "original-contribution", "versions[0].contribution is not a well-formed OBJECT_REF." },
    };

    [Theory]
    [MemberData(nameof(InvalidEnvelopes))]
    public async Task GivenAnEnvelopeTheJsonFormRefusesByName_WhenPostedAsXml_Then400NamingTheFieldButNotTheValue(string arrangement, string error)
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, InvalidEnvelope(arrangement), Xml);

        string text = await response.Content.ReadAsStringAsync();
        await ShouldBeInvalidAsync(response, error);
        text.ShouldNotContain(Secret);
        _requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnXmlEnvelopeWithoutVersions_WhenPosted_Then400AsItsJsonFormIs()
    {
        await using OpenEhrFactory factory = Factory();
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, Contributions.Xml(Contributions.Body([])), Xml);

        await ShouldBeInvalidAsync(response, "A contribution needs at least one version.");
    }

    [Fact]
    public async Task GivenAnXmlBodyOverTheBodyLimit_WhenPosted_Then413AndNothingIsCommitted()
    {
        await using OpenEhrFactory factory = Factory().WithSetting("OpenEhr:Api:MaxJsonBodyBytes", "2000");
        using HttpClient client = factory.CreateClient();
        string ehrId = await ArrangeEhrAsync(client);
        string xml = Contributions.Xml(Contributions.Body([Contributions.Create(Compositions.Evaluation)]));
        xml.Length.ShouldBeGreaterThan(2000);

        using HttpResponseMessage response = await PostXmlAsync(client, ehrId, xml, Xml);

        (await response.ShouldBeOpenEhrErrorAsync(413)).ShouldBe("Payload Too Large");
        _requests.OfType<CommitContributionCommand>().ShouldBeEmpty();
    }

    private static string InvalidEnvelope(string arrangement)
    {
        JsonObject Version() => Contributions.Create(Compositions.Evaluation);
        XElement Root(params JsonObject[] versions) => Contributions.XmlRoot(Contributions.Body(versions));
        XElement root;
        switch (arrangement)
        {
            case "signature":
                root = Root(Version());
                root.Element(Rm + "versions")!.Add(new XElement(Rm + "signature", Secret));
                break;
            case "attestations":
                root = Root(Version());
                root.Element(Rm + "versions")!.Add(new XElement(Rm + "attestations", new XAttribute(Xsi + "type", "ATTESTATION"), new XElement(Rm + "reason", Secret)));
                break;
            case "uid":
                root = Contributions.XmlRoot(Contributions.Body([Version()], uid: Secret));
                break;
            case "uid-extension":
                root = Contributions.XmlRoot(Contributions.Body([Version()], uid: $"{ContributionUid}::{Secret}"));
                break;
            case "no-audit":
                root = Root(Version());
                root.Element(Rm + "audit")!.Remove();
                break;
            case "audit-system-id":
                root = Contributions.XmlRoot(Contributions.Body([Version()], Contributions.Audit(systemId: $"{Secret} x")));
                break;
            case "commit-audit-system-id":
                root = Root(Version(), Contributions.Create(Compositions.EvaluationRevised, Contributions.Audit(systemId: $"x::{Secret}")));
                break;
            case "audit-time":
                root = Root(Version());
                root.Element(Rm + "audit")!.Element(Rm + "change_type")!.AddBeforeSelf(TimeCommitted());
                break;
            case "commit-audit-time":
                root = Root(Version(), Version());
                root.Elements(Rm + "versions").Last().Element(Rm + "commit_audit")!.Element(Rm + "change_type")!.AddBeforeSelf(TimeCommitted());
                break;
            case "original-uid":
                root = Root(Version());
                XElement original = root.Element(Rm + "versions")!;
                original.Add(new XAttribute(Xsi + "type", "ORIGINAL_VERSION"));
                original.AddFirst(new XElement(Rm + "uid", new XElement(Rm + "value", Secret)));
                break;
            case "original-contribution":
                root = Root(Version());
                XElement withContribution = root.Element(Rm + "versions")!;
                withContribution.Add(new XAttribute(Xsi + "type", "ORIGINAL_VERSION"));
                withContribution.AddFirst(new XElement(
                    Rm + "contribution",
                    new XElement(Rm + "id", new XAttribute(Xsi + "type", "HIER_OBJECT_ID"), new XElement(Rm + "value", Secret + "!")),
                    new XElement(Rm + "namespace", "local"),
                    new XElement(Rm + "type", "CONTRIBUTION")));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(arrangement), arrangement, null);
        }

        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement TimeCommitted() => new(Rm + "time_committed", new XElement(Rm + "value", Secret));

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time, CultureInfo.InvariantCulture);

    private static async Task<HttpResponseMessage> PostXmlAsync(
        HttpClient client, string ehrId, string body, string contentType, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/ehr/{ehrId}/contribution")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value).ShouldBeTrue();
        }

        return await client.SendAsync(request);
    }

    private static async Task ShouldBeInvalidAsync(HttpResponseMessage response, string error)
    {
        (string message, IReadOnlyList<string> errors) = await response.ShouldBeOpenEhrErrorWithItemsAsync(400);
        message.ShouldBe(OpenEhrProblemResults.InvalidMessage);
        errors.ShouldBe([error]);
    }

    // An ORIGINAL_VERSION as committed: the tenant's system id and the commit time stamped over its commit audit.
    private static async Task<JsonDocument> ShouldBeVersionAsync(
        HttpResponseMessage response, string changeType, string committer, string? description, string lifecycleState)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        JsonDocument document = await response.ReadJsonAsync();
        JsonElement audit = document.RootElement.GetProperty("commit_audit");
        audit.GetProperty("system_id").GetString().ShouldBe("ignixa-openehr");
        audit.GetProperty("time_committed").GetProperty("value").GetString().ShouldBe(Commit);
        audit.GetProperty("change_type").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe(changeType);
        audit.GetProperty("committer").GetProperty("name").GetString().ShouldBe(committer);
        if (description is null)
        {
            audit.TryGetProperty("description", out _).ShouldBeFalse();
        }
        else
        {
            audit.GetProperty("description").GetProperty("value").GetString().ShouldBe(description);
        }

        document.RootElement.GetProperty("lifecycle_state").GetProperty("defining_code").GetProperty("code_string").GetString().ShouldBe(lifecycleState);

        return document;
    }

    private async Task<string> ArrangeEhrAsync(HttpClient client)
    {
        await client.UploadEvaluationTemplateAsync();
        _clock.Now = At(Commit).AddHours(-1);
        string ehrId = await client.CreateEhrAsync();
        _clock.Now = At(Commit);

        return ehrId;
    }

    private OpenEhrFactory Factory() => OpenEhrFactory.LocalDemo().WithContainer(builder =>
    {
        _clock.Register(builder);
        RecordingMediator.Register(builder, _requests);
    });
}
