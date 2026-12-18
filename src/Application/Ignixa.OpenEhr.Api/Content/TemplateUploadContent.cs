// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Content;

internal static class TemplateUploadContent
{
    // Both template writes bound the bytes before any text exists, then decode strictly. OPT validation is Application's.
    public static async Task<(string? Xml, OpenEhrErrorResult? Error)> ReadAsync(
        HttpRequest request, long limit, CancellationToken cancellationToken)
    {
        byte[]? body = await OpenEhrRequestBody.ReadAsync(request, limit, cancellationToken);
        if (body is null)
        {
            return (null, OpenEhrErrorResult.Of(
                StatusCodes.Status413PayloadTooLarge,
                string.Create(CultureInfo.InvariantCulture, $"The template is larger than the {limit} bytes this server accepts.")));
        }

        if (!TemplateXmlEncoding.TryDecode(body, request.ContentType, out string? optXml, out string? decodeError))
        {
            return (null, OpenEhrProblemResults.ToResult(new OpenEhrProblem.Invalid([decodeError]), OpenEhrProblemContext.None));
        }

        return (optXml, null);
    }
}
