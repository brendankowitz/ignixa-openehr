// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Api.Configuration;

/// <summary>Api settings, bound from <c>OpenEhr:Api</c> and validated at host start.</summary>
public sealed class OpenEhrApiOptions
{
    /// <summary>The configuration section these options bind from.</summary>
    public const string SectionName = "OpenEhr:Api";

    /// <summary>
    /// The default <see cref="MaxTemplateUploadBytes"/>: 16 MiB. The largest vendored CNF template is about 310 KB and
    /// real OPTs rarely pass a few MB, while an upload is held several times over while it is decoded (up to two bytes
    /// per character), parsed and stored, so the default leaves ample headroom without letting one request pin hundreds
    /// of MB. It is also below the host's 30,000,000-byte Kestrel body limit, so an oversized template gets the template
    /// specific 413 rather than the server's generic one.
    /// </summary>
    public const long DefaultMaxTemplateUploadBytes = 16L * 1024 * 1024;

    /// <summary>
    /// The highest <see cref="MaxTemplateUploadBytes"/>: the parser's character limit
    /// (<see cref="OperationalTemplateParser.DefaultMaxCharactersInDocument"/>) at four bytes per character, the most any
    /// supported encoding spends on one, so no larger upload could parse.
    /// </summary>
    public const long MaxTemplateUploadBytesLimit = OperationalTemplateParser.DefaultMaxCharactersInDocument * 4;

    /// <summary>
    /// Gets or sets the most bytes a template upload may have. The body is read only up to this many bytes plus one, so
    /// a larger upload is answered 413 without being buffered. Kestrel's <c>Kestrel:Limits:MaxRequestBodySize</c> still
    /// applies first; raise it too when raising this above it.
    /// </summary>
    public long MaxTemplateUploadBytes { get; set; } = DefaultMaxTemplateUploadBytes;
}
