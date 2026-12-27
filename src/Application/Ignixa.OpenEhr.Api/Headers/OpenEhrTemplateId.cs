// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Headers;

internal static class OpenEhrTemplateId
{
    public static OpenEhrResult<string> From(HttpRequest request, OpenEhrApplicationOptions options)
    {
        StringValues standard = request.Headers["openehr-template-id"];
        StringValues alias = request.Headers["openEHR-TEMPLATE_ID"];
        string? value = standard.Count == 1 && alias.Count == 0 ? standard[0]
            : standard.Count == 0 && alias.Count == 1 ? alias[0]
            : null;
        if (string.IsNullOrWhiteSpace(value)
            || value is "." or ".."
            || value.AsSpan().IndexOfAny('/', '\\', ',') >= 0
            || value.Any(char.IsControl)
            || Encoding.UTF8.GetByteCount(value) > options.TemplateIdMaxUtf8Bytes)
        {
            return new OpenEhrProblem.Invalid(["Supply exactly one valid openehr-template-id header value."]);
        }

        return value;
    }
}
