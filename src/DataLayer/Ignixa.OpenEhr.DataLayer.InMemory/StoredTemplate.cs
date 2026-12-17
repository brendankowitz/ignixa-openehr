// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A stored template with its revision, taken once when the template is stored (before the tenant lock) and published
/// with the record as one dictionary entry, so a commit compares a stored revision rather than hashing OPT text under the
/// lock. <see cref="Revision"/> is null when the text has no UTF-8 encoding (an unpaired surrogate): such a text has no
/// revision, so no revision a commit states matches it.
/// </summary>
internal sealed record StoredTemplate(TemplateRecord Record, TemplateRevision? Revision)
{
    /// <summary>Returns <paramref name="record"/> with the revision of its text.</summary>
    public static StoredTemplate Of(TemplateRecord record)
    {
        try
        {
            return new(record, TemplateRevision.Of(record.OptXml));
        }
        catch (EncoderFallbackException)
        {
            // Upload refuses such text, but a store may be given it directly; it is stored and simply never matches.
            return new(record, null);
        }
    }
}
