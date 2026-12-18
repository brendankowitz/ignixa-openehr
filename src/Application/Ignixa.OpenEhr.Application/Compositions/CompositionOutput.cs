// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// The representation of the committed composition a simplified-format write answers with, as the Api negotiated it:
/// none (a minimal or identifier response), canonical JSON, canonical XML in a namespace, FLAT or STRUCTURED. A closed
/// hierarchy.
/// </summary>
public abstract record CompositionOutput
{
    private CompositionOutput()
    {
    }

    /// <summary>Gets the media type of the representation, or null for <see cref="None"/>.</summary>
    public abstract string? MediaType { get; }

    /// <summary>No representation: the response carries none.</summary>
    public sealed record None : CompositionOutput
    {
        public override string? MediaType => null;
    }

    /// <summary>Canonical JSON (<c>application/json</c>).</summary>
    public sealed record CanonicalJson : CompositionOutput
    {
        public override string MediaType => "application/json";
    }

    /// <summary>Canonical XML (<c>application/xml</c>) in the namespace <paramref name="Namespace"/>.</summary>
    public sealed record CanonicalXml(OpenEhrXmlNamespace Namespace) : CompositionOutput
    {
        public override string MediaType => "application/xml";
    }

    /// <summary>FLAT (<c>application/openehr.wt.flat+json</c>).</summary>
    public sealed record Flat : CompositionOutput
    {
        public override string MediaType => "application/openehr.wt.flat+json";
    }

    /// <summary>STRUCTURED (<c>application/openehr.wt.structured+json</c>).</summary>
    public sealed record Structured : CompositionOutput
    {
        public override string MediaType => "application/openehr.wt.structured+json";
    }
}
