// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Autofac;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using NSubstitute;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// F50 and F53: an uploaded OPT is decoded strictly, and a read serves bytes whose charset and XML declaration agree.
/// Each case decodes the response by its charset and compares the text with the declaration it carries.
/// </summary>
public sealed partial class TemplateEncodingEndpointTests
{
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";

    [Fact]
    public async Task GivenAUtf8Document_WhenUploadedAndRead_ThenUtf8WithAMatchingDeclaration()
    {
        string document = Templates.Text("minimal_evaluation.opt");

        (string charset, string text) = await UploadAndReadAsync(Encoding.UTF8.GetBytes(document), "application/xml");

        charset.ShouldBe("utf-8");
        text.ShouldBe(document);
        DeclaredEncoding(text).ShouldBe(charset, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task GivenAUtf16DeclaredDocumentWithItsByteOrderMark_WhenUploadedAndRead_ThenUtf16WithAMatchingDeclaration()
    {
        string document = WithDeclaration("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
        byte[] body = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(document)];

        (string charset, string text) = await UploadAndReadAsync(body, "application/xml");

        charset.ShouldBe("UTF-16");
        text.ShouldBe(document);
        DeclaredEncoding(text).ShouldBe(charset);
    }

    [Fact]
    public async Task GivenAnIso88591DeclaredDocumentWithNonAsciiText_WhenUploadedAndRead_ThenIso88591WithAMatchingDeclaration()
    {
        string document = WithDeclaration("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>").Replace("<!--", "<!-- caf\u00e9 na\u00efve ", StringComparison.Ordinal);
        byte[] body = Encoding.Latin1.GetBytes(document);

        (string charset, string text) = await UploadAndReadAsync(body, "application/xml");

        charset.ShouldBe("ISO-8859-1");
        text.ShouldBe(document);
        text.ShouldContain("caf\u00e9 na\u00efve");
        DeclaredEncoding(text).ShouldBe(charset);
    }

    [Fact]
    public async Task GivenADocumentDeclaringAnUnsupportedEncoding_WhenUploadedAsUtf8AndRead_ThenTheDeclarationIsRewrittenToUtf8()
    {
        string document = WithDeclaration("<?xml version=\"1.0\" encoding=\"x-unknown\"?>");

        (string charset, string text) = await UploadAndReadAsync(Encoding.UTF8.GetBytes(document), "application/xml; charset=utf-8");

        charset.ShouldBe("utf-8");
        text.ShouldBe(WithDeclaration("<?xml version=\"1.0\" encoding=\"UTF-8\"?>"));
        DeclaredEncoding(text).ShouldBe(charset, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task GivenAnIso88591DeclaredDocument_WhenUploadedWithPreferRepresentation_ThenTheSameEncodingRulesApply()
    {
        string document = WithDeclaration("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>").Replace("<!--", "<!-- \u00e9 ", StringComparison.Ordinal);
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.UploadAsync("/openehr/v1", Encoding.Latin1.GetBytes(document), prefer: "return=representation");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Content.Headers.ContentType.ShouldNotBeNull().CharSet.ShouldBe("ISO-8859-1");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Encoding.Latin1.GetBytes(document));
    }

    [Fact]
    public async Task GivenAStoredTemplateThatNoEncodingCanWrite_WhenRead_ThenAFixed500WithoutTheTemplate()
    {
        ITemplateStore store = Substitute.For<ITemplateStore>();
        store.GetAsync(Arg.Any<TenantId>(), "corrupt", Arg.Any<CancellationToken>())
            .Returns(new TemplateRecord("corrupt", "<template>secret\uD800</template>", "c", "a", DateTimeOffset.UnixEpoch));
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo().WithContainer(builder => builder.RegisterInstance(store).As<ITemplateStore>());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetTemplateAsync("/openehr/v1", "corrupt");

        string body = await response.Content.ReadAsStringAsync();
        (await response.ShouldBeOpenEhrErrorAsync(500)).ShouldStartWith("A stored template could not be read. Trace id: ");
        body.ShouldNotContain("secret");
        body.ShouldNotContain("Exception");
    }

    private static string WithDeclaration(string declaration) =>
        Templates.Text("minimal_evaluation.opt").Replace(Declaration, declaration, StringComparison.Ordinal);

    private static async Task<(string Charset, string Text)> UploadAndReadAsync(byte[] body, string contentType)
    {
        await using OpenEhrFactory factory = OpenEhrFactory.LocalDemo();
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage upload = await client.UploadAsync("/openehr/v1", body, contentType);
        upload.StatusCode.ShouldBe(HttpStatusCode.Created, await upload.Content.ReadAsStringAsync());

        using HttpResponseMessage response = await client.GetTemplateAsync("/openehr/v1", Templates.MinimalEvaluationId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/xml");

        return (response.Content.Headers.ContentType.CharSet.ShouldNotBeNull(), await response.ReadXmlTextAsync());
    }

    private static string DeclaredEncoding(string text) => EncodingDeclaration().Match(text).Groups["name"].Value;

    [GeneratedRegex(@"\A<\?xml[^>]*encoding=""(?<name>[^""]*)""")]
    private static partial Regex EncodingDeclaration();
}
