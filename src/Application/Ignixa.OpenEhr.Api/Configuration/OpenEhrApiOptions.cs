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
    /// The default <see cref="MaxContributionVersions"/>: 500. A contribution groups the versions of one clinical event or
    /// one data migration step; hundreds are already far beyond either, while each version is read, validated against its
    /// template and committed in one transaction, so the bound keeps one request's work and error report proportionate.
    /// </summary>
    public const int DefaultMaxContributionVersions = 500;

    /// <summary>The highest <see cref="MaxContributionVersions"/>: 10,000.</summary>
    public const int MaxContributionVersionsLimit = 10_000;

    /// <summary>
    /// The default <see cref="MaxJsonBodyBytes"/>: 10 MiB. A canonical JSON COMPOSITION is typically tens of KB and rarely
    /// a few hundred; a contribution of hundreds of them still fits. A JSON body is buffered whole and then materialised
    /// as an RM object graph several times its size, so the default keeps one request's memory proportionate. It is also
    /// below the host's 30,000,000-byte Kestrel body limit and independent of <see cref="MaxTemplateUploadBytes"/>, so
    /// raising the server limit for large template uploads does not raise it.
    /// </summary>
    public const long DefaultMaxJsonBodyBytes = 10L * 1024 * 1024;

    /// <summary>
    /// The highest <see cref="MaxJsonBodyBytes"/>: 100 MiB. Above that, one request's buffer and its RM object graph reach
    /// hundreds of MB, which no realistic COMPOSITION, EHR_STATUS or contribution needs.
    /// </summary>
    public const long MaxJsonBodyBytesLimit = 100L * 1024 * 1024;

    /// <summary>
    /// The default <see cref="MaxFhirConnectBodyBytes"/>: 8 MiB, the FHIR Connect engine's own raw bound on a source
    /// (8 MiB including formatting, 4 MiB written compactly), so a body the engine could read is never refused here.
    /// </summary>
    public const long DefaultMaxFhirConnectBodyBytes = 8L * 1024 * 1024;

    /// <summary>The highest <see cref="MaxFhirConnectBodyBytes"/>: 100 MiB, as for <see cref="MaxJsonBodyBytes"/>.</summary>
    public const long MaxFhirConnectBodyBytesLimit = 100L * 1024 * 1024;

    /// <summary>
    /// Gets or sets the most bytes a template upload may have. The body is read only up to this many bytes plus one, so
    /// a larger upload is answered 413 without being buffered. Kestrel's <c>Kestrel:Limits:MaxRequestBodySize</c> still
    /// applies first; raise it too when raising this above it.
    /// </summary>
    public long MaxTemplateUploadBytes { get; set; } = DefaultMaxTemplateUploadBytes;

    /// <summary>
    /// Gets or sets the most versions a contribution may have. The request body is first read within
    /// <see cref="MaxJsonBodyBytes"/>; the <c>versions</c> array is then counted over the buffered body before the
    /// envelope is parsed. A longer one is answered 400 (<c>versions has more than N items.</c>).
    /// </summary>
    public int MaxContributionVersions { get; set; } = DefaultMaxContributionVersions;

    /// <summary>
    /// Gets or sets the most bytes an RM request body (an EHR_STATUS or a COMPOSITION in canonical JSON or canonical XML, or
    /// a contribution) may have. The effective limit is the lower of this and the server's request body limit when the
    /// server reports one; a body over it is answered 413 before it is buffered (a declared <c>Content-Length</c> over it
    /// is refused unread, and at most the limit plus one byte is read otherwise). Template uploads are bounded by
    /// <see cref="MaxTemplateUploadBytes"/> instead.
    /// </summary>
    public long MaxJsonBodyBytes { get; set; } = DefaultMaxJsonBodyBytes;

    /// <summary>
    /// Gets or sets the most bytes a FHIR Connect request body (<c>$toopenehr</c>, <c>$commit</c>, <c>$tofhir</c>) may
    /// have. It is enforced at the transport: the server's request body limit for the request is lowered to it when the
    /// server lets it be changed (so the server itself stops a longer chunked body), a declared <c>Content-Length</c> over
    /// it is refused unread, and at most the limit plus one byte is read otherwise; over it is 413. The effective limit is
    /// the lower of this and the server's own; <c>$tofhir</c>, whose body is JSON the Api parses, is also bounded by
    /// <see cref="MaxJsonBodyBytes"/>. Raising it above <see cref="DefaultMaxFhirConnectBodyBytes"/> does not let the
    /// engine read more: it reports a larger source as a <c>limit</c> issue.
    /// </summary>
    public long MaxFhirConnectBodyBytes { get; set; } = DefaultMaxFhirConnectBodyBytes;
}
