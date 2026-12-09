// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>An audit whose caller-supplied parts are validated; the server stamps the rest when it commits.</summary>
internal sealed record ResolvedAudit(PartyProxy? Committer, DvText? Description, DvCodedText ChangeType)
{
    /// <summary>
    /// Builds the AUDIT_DETAILS: <paramref name="systemId"/>, <paramref name="timeCommitted"/> as ISO 8601 extended with
    /// milliseconds and offset, and the committer (or one named <paramref name="defaultCommitterName"/>).
    /// </summary>
    public AuditDetails ToAuditDetails(string systemId, DateTimeOffset timeCommitted, string defaultCommitterName) =>
        new()
        {
            SystemId = systemId,
            TimeCommitted = new DvDateTime
            {
                Value = timeCommitted.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
            },
            ChangeType = ChangeType,
            Description = Description,
            Committer = Committer ?? new PartyIdentified { Name = defaultCommitterName },
        };
}