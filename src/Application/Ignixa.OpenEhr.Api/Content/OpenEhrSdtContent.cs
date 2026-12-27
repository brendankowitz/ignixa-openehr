// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Content;

internal static class OpenEhrSdtContent
{
    public static IReadOnlyList<string> Representations { get; } =
        [OpenEhrMediaTypes.Json, OpenEhrMediaTypes.Xml, OpenEhrMediaTypes.FlatWebTemplate, OpenEhrMediaTypes.StructuredWebTemplate];

    public static SdtShape? InputShape(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? type))
        {
            return null;
        }

        return type.MediaType.Equals(OpenEhrMediaTypes.FlatWebTemplate, StringComparison.OrdinalIgnoreCase) ? SdtShape.Flat
            : type.MediaType.Equals(OpenEhrMediaTypes.StructuredWebTemplate, StringComparison.OrdinalIgnoreCase) ? SdtShape.Structured
            : null;
    }

    public static CompositionOutput SelectOutput(HttpContext context) =>
        OpenEhrAccept.Select(context.Request, Representations) switch
        {
            OpenEhrMediaTypes.Json => new CompositionOutput.CanonicalJson(),
            OpenEhrMediaTypes.Xml => new CompositionOutput.CanonicalXml(OpenEhrRmContent.XmlNamespace(context)),
            OpenEhrMediaTypes.FlatWebTemplate => new CompositionOutput.Flat(),
            OpenEhrMediaTypes.StructuredWebTemplate => new CompositionOutput.Structured(),
            _ => throw new InvalidOperationException("The endpoint did not negotiate a composition representation."),
        };

    public static IResult Result(CompositionDocument document, int statusCode) =>
        new OpenEhrBytesResult(document.Content, document.MediaType switch
        {
            OpenEhrMediaTypes.Xml => OpenEhrRmContent.XmlContentType,
            OpenEhrMediaTypes.Json => OpenEhrJsonContent.ContentType,
            _ => document.MediaType,
        }, statusCode);
}
