// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Builder;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>Endpoint convention for <see cref="OpenEhrMediaTypesMetadata"/>.</summary>
public static class OpenEhrMediaTypesEndpointConventionBuilderExtensions
{
    /// <summary>Declares the media types the endpoint consumes and produces.</summary>
    public static TBuilder WithOpenEhrMediaTypes<TBuilder>(this TBuilder builder, IReadOnlyList<string> consumes, IReadOnlyList<string> produces)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new OpenEhrMediaTypesMetadata(consumes, produces));
    }

    /// <summary>
    /// Declares the media types the endpoint consumes and that its success answer has no representation, so
    /// <c>Accept</c> is not checked (see <see cref="OpenEhrMediaTypesMetadata.WithoutRepresentation"/>).
    /// </summary>
    public static TBuilder WithOpenEhrNoRepresentation<TBuilder>(this TBuilder builder, IReadOnlyList<string> consumes)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(OpenEhrMediaTypesMetadata.WithoutRepresentation(consumes));
    }
}
