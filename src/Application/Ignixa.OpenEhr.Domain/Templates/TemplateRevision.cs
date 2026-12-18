// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>
/// The revision of a stored template: the lower-case hexadecimal SHA-256 of its <see cref="TemplateRecord.OptXml"/>,
/// encoded as strict UTF-8 (no byte order mark added; a leading U+FEFF of the text itself is hashed as its three bytes;
/// no normalisation of any kind). Two texts have one revision exactly when they are ordinal-equal, so a template replaced
/// by different text has a new revision, and one deleted and added again with the same text has its old one. The
/// application and every store take revisions only through <see cref="Of"/>, so they agree on which text has which
/// revision (see <see cref="Storage.ContributionWrite.ExpectedTemplates"/>).
/// </summary>
public sealed record TemplateRevision
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private TemplateRevision(string value)
    {
        Value = value;
    }

    /// <summary>Gets the 64 lower-case hexadecimal digits of the SHA-256.</summary>
    public string Value { get; }

    /// <summary>Returns the revision of <paramref name="optXml"/>, a template's stored text.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="optXml"/> is null.</exception>
    /// <exception cref="EncoderFallbackException">
    /// <paramref name="optXml"/> has an unpaired surrogate, which no UTF-8 encodes (template upload refuses such text).
    /// </exception>
    public static TemplateRevision Of(string optXml)
    {
        ArgumentNullException.ThrowIfNull(optXml);
        return new(Convert.ToHexStringLower(SHA256.HashData(StrictUtf8.GetBytes(optXml))));
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
