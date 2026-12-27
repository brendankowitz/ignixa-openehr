// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>The change type, lifecycle state and audit that the contributions of the round trips carry.</summary>
internal static class ContributionParts
{
    /// <summary>An audit with the <c>openehr</c> terminology change type <paramref name="changeType"/> and a committer.</summary>
    public static OpenEhrUpdateAudit Audit(string changeType, string code) => new(Code(changeType, code), new PartySelf());

    /// <summary>A <see cref="DvCodedText"/> in the <c>openehr</c> terminology.</summary>
    public static DvCodedText Code(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
    };
}
