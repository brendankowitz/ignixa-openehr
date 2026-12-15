// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Headers;

/// <summary>
/// Endpoint metadata: every answer of the endpoint carries <c>Cache-Control: no-store</c>, whichever component writes it
/// (the handler, an endpoint filter, authorization, or the exception middleware). <see cref="ApplyAsync"/> runs after
/// routing and sets the header when the response starts, so the exception middleware clearing a failed response's
/// headers does not drop it.
/// </summary>
internal sealed class OpenEhrNoStoreMetadata
{
    private OpenEhrNoStoreMetadata()
    {
    }

    /// <summary>The one instance; the metadata has no state.</summary>
    public static OpenEhrNoStoreMetadata Instance { get; } = new();

    /// <summary>Middleware: marks the response of an endpoint with this metadata, then runs the rest of the pipeline.</summary>
    public static Task ApplyAsync(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<OpenEhrNoStoreMetadata>() is not null)
        {
            HttpResponse response = context.Response;
            response.OnStarting(() =>
            {
                response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            });
        }

        return next(context);
    }
}
