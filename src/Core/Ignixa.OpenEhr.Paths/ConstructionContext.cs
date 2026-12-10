// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Caller-owned composition and entry metadata. Missing required inputs are reported by the builder.</summary>
/// <remarks>
/// Keep the supplied RM objects unchanged while finalizing. Each build copies them before putting them in
/// its result. The template ID must match the OPT; the builder stamps archetype details with
/// <see cref="RmRelease.Version"/>, not a caller-supplied or package version.
/// </remarks>
public sealed record ConstructionContext(
    PartyProxy? Composer,
    PartyProxy? Subject,
    CodePhrase? Language,
    CodePhrase? Territory,
    DvCodedText? Category,
    DvDateTime? StartTime,
    DvCodedText? Setting,
    string? TemplateId)
{
    /// <summary>Optional facility used when there is no explicit facility write.</summary>
    public PartyIdentified? HealthCareFacility { get; init; }

    /// <summary>
    /// The encoding supplied to entries with no explicit encoding write. Null (the default) requires
    /// each entry's encoding to be written explicitly. To opt into UTF-8, supply a code phrase with
    /// terminology <c>IANA_character-sets</c> and code <c>UTF-8</c>.
    /// </summary>
    public CodePhrase? DefaultEncoding { get; init; }
}
