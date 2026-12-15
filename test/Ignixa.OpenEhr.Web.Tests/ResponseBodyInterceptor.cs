// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// Gives every request, outside the app's whole pipeline (the developer exception page included), a response body whose
/// writes are handed to <paramref name="write"/> with the request and the server's own body. A test uses it to make a
/// failure happen inside the app while it writes a response: after the server has started the response, or after the
/// client has gone away.
/// </summary>
internal sealed class ResponseBodyInterceptor(Func<HttpContext, Stream, ReadOnlyMemory<byte>, Task> write) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Response.Body = new InterceptedResponseBody(context, context.Response.Body, write);

                return nextMiddleware(context);
            });
            next(app);
        };
}
