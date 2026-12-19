// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// Reads and writes the RM resources of the EHR API in either canonical representation (ITS-REST 1.1.0 overview, "Data
/// representation"): canonical JSON, the default, or canonical XML. A request body is read as its <c>Content-Type</c>
/// says and a response is written as the request's <c>Accept</c> prefers (<see cref="OpenEhrAccept.Select"/>), each
/// independently of the other. Every route that uses this declares both media types it consumes or produces, so the
/// content negotiation filter has already refused a request that names neither.
/// </summary>
internal static class OpenEhrRmContent
{
    /// <summary>The content type of every canonical XML response.</summary>
    public const string XmlContentType = "application/xml; charset=utf-8";

    // Canonical JSON first: it is the server's preference when the client has none.
    private static readonly string[] Representations = [OpenEhrMediaTypes.Json, OpenEhrMediaTypes.Xml];

    /// <summary>
    /// Reads the request body as <typeparamref name="T"/> in the representation its <c>Content-Type</c> names, within the
    /// JSON body limit, which bounds every RM request body. Canonical JSON is read by
    /// <see cref="OpenEhrJsonContent.ReadAsync{T}"/>; canonical XML, in either openEHR namespace, by <see cref="OpenEhrXml"/>,
    /// and a body that is not canonical XML for <typeparamref name="T"/> is <see cref="OpenEhrProblem.Invalid"/> with a
    /// fixed message that neither quotes nor locates the input.
    /// </summary>
    /// <exception cref="BadHttpRequestException">The body is over the JSON body limit: status 413.</exception>
    public static async Task<OpenEhrResult<T>> ReadAsync<T>(HttpRequest request, OpenEhrApiOptions options, CancellationToken cancellationToken)
        where T : class
    {
        return IsXml(request)
            ? ReadXml<T>(await OpenEhrJsonContent.ReadBodyAsync(request, options, cancellationToken))
            : await OpenEhrJsonContent.ReadAsync<T>(request, options, cancellationToken);
    }

    /// <summary>Reads an optional request body as <see cref="ReadAsync{T}"/> does; null when the body has no bytes at all.</summary>
    /// <exception cref="BadHttpRequestException">As for <see cref="ReadAsync{T}"/>.</exception>
    public static async Task<OpenEhrResult<T>?> ReadOptionalAsync<T>(HttpRequest request, OpenEhrApiOptions options, CancellationToken cancellationToken)
        where T : class
    {
        if (!IsXml(request))
        {
            return await OpenEhrJsonContent.ReadOptionalAsync<T>(request, options, cancellationToken);
        }

        byte[] body = await OpenEhrJsonContent.ReadBodyAsync(request, options, cancellationToken);

        return body.Length == 0 ? null : ReadXml<T>(body);
    }

    /// <summary>
    /// A response with <paramref name="statusCode"/> whose body is <paramref name="rmObject"/> in the representation the
    /// request prefers: canonical JSON, or canonical XML in the configured namespace
    /// (<see cref="OpenEhrCanonicalXmlOptions.CanonicalXmlNamespace"/>). Content canonical XML cannot carry is answered as
    /// <see cref="Result(HttpContext, int, Func{byte[]}, Func{OpenEhrXmlNamespace, byte[]}, IResult?)"/> describes.
    /// </summary>
    public static IResult Result(HttpContext context, object rmObject, int statusCode = StatusCodes.Status200OK, IResult? committed = null) =>
        Result(
            context,
            statusCode,
            () => OpenEhrJson.SerializeToUtf8Bytes(rmObject),
            ns => OpenEhrXml.SerializeToUtf8Bytes(rmObject, ns),
            committed);

    /// <summary>
    /// A response with <paramref name="statusCode"/> whose body is <paramref name="json"/> or <paramref name="xml"/> (written
    /// in the configured namespace), as the request prefers. Either body is written in full before the response starts.
    /// Content can have a canonical JSON form but no canonical XML one (text XML 1.0 has no characters for, such as U+0000;
    /// an Integer64 a Real attribute cannot hold exactly), and the XML writer reports content it cannot write as
    /// <see cref="OpenEhrXmlException"/>, the only exception handled here. Such content is then answered as canonical JSON
    /// when the request also accepts it; otherwise a read (<paramref name="committed"/>
    /// null) is a fixed 406, and a write that has already been committed is answered <paramref name="committed"/>, its
    /// minimal answer, without the <c>Preference-Applied</c> it did not honour. Neither answer quotes the content.
    /// </summary>
    public static IResult Result(
        HttpContext context, int statusCode, Func<byte[]> json, Func<OpenEhrXmlNamespace, byte[]> xml, IResult? committed = null)
    {
        switch (Representation(context.Request))
        {
            case OpenEhrMediaTypes.Json:
                return new OpenEhrBytesResult(json(), OpenEhrJsonContent.ContentType, statusCode);
            case OpenEhrMediaTypes.Xml:
                try
                {
                    return XmlResult(xml(XmlNamespace(context)), statusCode);
                }
                catch (OpenEhrXmlException)
                {
                    if (OpenEhrAccept.Allows(context.Request, OpenEhrMediaTypes.Json))
                    {
                        return new OpenEhrBytesResult(json(), OpenEhrJsonContent.ContentType, statusCode);
                    }

                    if (committed is null)
                    {
                        return NotXmlExpressible();
                    }

                    context.Response.Headers.Remove(OpenEhrPrefer.AppliedHeaderName);

                    return committed;
                }

            default:
                return NotAcceptable();
        }
    }

    /// <summary>
    /// The representation of a response to <paramref name="request"/>: <see cref="OpenEhrMediaTypes.Json"/>,
    /// <see cref="OpenEhrMediaTypes.Xml"/>, or null when it accepts neither.
    /// </summary>
    public static string? Representation(HttpRequest request) => OpenEhrAccept.Select(request, Representations);

    /// <summary>The namespace canonical XML responses are written in.</summary>
    public static OpenEhrXmlNamespace XmlNamespace(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<OpenEhrCanonicalXmlOptions>>().Value.CanonicalXmlNamespace;

    /// <summary>A response with <paramref name="statusCode"/> whose body is the canonical XML document <paramref name="xml"/>.</summary>
    public static IResult XmlResult(byte[] xml, int statusCode) => new OpenEhrBytesResult(xml, XmlContentType, statusCode);

    /// <summary>The 406 for a request that accepts neither representation, as the content negotiation filter words it.</summary>
    public static OpenEhrErrorResult NotAcceptable() => OpenEhrErrorResult.Of(
        StatusCodes.Status406NotAcceptable,
        $"The requested media type is not supported; this resource produces {string.Join(", ", Representations)}.");

    /// <summary>The 406 for a read that accepts only canonical XML of content canonical XML cannot carry.</summary>
    private static OpenEhrErrorResult NotXmlExpressible() => OpenEhrErrorResult.Of(
        StatusCodes.Status406NotAcceptable,
        $"The requested media type is not supported; this resource has content canonical XML cannot carry, so it is produced as {OpenEhrMediaTypes.Json} only.");

    /// <summary>
    /// The 406 for a write that asks for <c>Prefer: return=identifier</c>, whose <c>{"uid": ...}</c> body has no canonical XML
    /// form, but does not accept JSON; null when the write may go ahead. A write checks this before it reads or changes
    /// anything, so a refused answer leaves nothing behind.
    /// </summary>
    public static OpenEhrErrorResult? IdentifierNotAcceptable(HttpRequest request) =>
        OpenEhrPrefer.From(request).Return == OpenEhrReturnPreference.Identifier && !OpenEhrAccept.Allows(request, OpenEhrMediaTypes.Json)
            ? OpenEhrErrorResult.Of(
                StatusCodes.Status406NotAcceptable,
                $"The requested media type is not supported; with this Prefer, this resource produces {OpenEhrMediaTypes.Json}.")
            : null;

    /// <summary>
    /// Whether the request body is canonical XML by its <c>Content-Type</c>; otherwise it is canonical JSON, the content
    /// negotiation filter having refused any other media type. Media type parameters are ignored, as that filter ignores
    /// them: the encoding of an XML body comes from its byte order mark or XML declaration, not from a charset parameter.
    /// </summary>
    internal static bool IsXml(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType)
        && contentType.MediaType.Equals(OpenEhrMediaTypes.Xml, StringComparison.OrdinalIgnoreCase);

    // The body is already within the JSON body limit, so the document budget is its own length: that limit, not the
    // reader's default budget, is what bounds an RM request body. Only OpenEhrXmlException is input that is not canonical
    // XML (and an XmlException from the root check, which reads the same bytes with the same parser); any other exception
    // is a defect and propagates.
    private static OpenEhrResult<T> ReadXml<T>(byte[] body)
        where T : class
    {
        try
        {
            if (!HasCanonicalRoot<T>(body))
            {
                return NotCanonicalXml<T>();
            }

            using MemoryStream stream = new(body, writable: false);

            return OpenEhrXml.Deserialize<T>(stream, new OpenEhrXmlReaderOptions { MaxDocumentSize = Math.Max(1, body.Length) });
        }
        catch (Exception exception) when (exception is OpenEhrXmlException or XmlException)
        {
            return NotCanonicalXml<T>();
        }
    }

    private static OpenEhrProblem.Invalid NotCanonicalXml<T>() =>
        new([$"The request body is not canonical XML for a {OpenEhrJsonContent.RmTypeName<T>()}."]);

    // OpenEhrXml reads a document as the type asked for whatever its root is called, so the root is checked first: the
    // type's canonical element, in either openEHR namespace. Only the start of the document is read.
    private static bool HasCanonicalRoot<T>(byte[] body)
    {
        using XmlReader reader = CreateXmlReader(body);

        return reader.MoveToContent() == XmlNodeType.Element
            && reader.LocalName == CanonicalRoot<T>()
            && reader.NamespaceURI is OpenEhrXml.V1NamespaceUri or OpenEhrXml.V2NamespaceUri;
    }

    private static string CanonicalRoot<T>() =>
        typeof(T) == typeof(EhrStatus) ? "ehr_status"
        : typeof(T) == typeof(Composition) ? "composition"
        : typeof(T) == typeof(Folder) ? "folder"
        : throw new InvalidOperationException($"{typeof(T).Name} is not read from a standalone canonical XML request.");

    /// <summary>
    /// The parser OpenEhrXml reads untrusted input with: no DTD (so no entity is declared or expanded), nothing resolved,
    /// comments and processing instructions skipped, whitespace kept, characters checked, and no more characters than the
    /// body has bytes. Each reader has its own name table, so the untrusted names are collected with it.
    /// </summary>
    internal static XmlReader CreateXmlReader(byte[] body) => XmlReader.Create(
        new MemoryStream(body, writable: false),
        new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = false,
            CheckCharacters = true,
            CloseInput = true,
            MaxCharactersInDocument = Math.Max(1, body.Length),
        });
}
