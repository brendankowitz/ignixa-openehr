// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// Controls the server request body limit the endpoints see: a middleware ahead of the whole pipeline replaces whatever
/// <see cref="IHttpMaxRequestBodySizeFeature"/> the test server provides, so a test states what a real server would report
/// (Kestrel with a raised limit, a host without the feature, or one whose limit is off).
/// </summary>
internal static class ServerBodyLimit
{
    /// <summary>Every request reports <paramref name="maxRequestBodySize"/> as the server limit (null: no limit).</summary>
    public static OpenEhrFactory WithServerBodyLimit(this OpenEhrFactory factory, long? maxRequestBodySize) =>
        factory.WithServices(services => services.AddSingleton<IStartupFilter>(new Filter(new Feature(maxRequestBodySize))));

    /// <summary>No request has an <see cref="IHttpMaxRequestBodySizeFeature"/>.</summary>
    public static OpenEhrFactory WithoutServerBodyLimitFeature(this OpenEhrFactory factory) =>
        factory.WithServices(services => services.AddSingleton<IStartupFilter>(new Filter(null)));

    private sealed class Filter(IHttpMaxRequestBodySizeFeature? feature) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Features.Set(feature);

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class Feature(long? maxRequestBodySize) : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => true;

        // Shared by every request, so read-only as a started Kestrel request's is.
        public long? MaxRequestBodySize
        {
            get => maxRequestBodySize;
            set => throw new InvalidOperationException("The server body limit is read-only in these tests.");
        }
    }
}
