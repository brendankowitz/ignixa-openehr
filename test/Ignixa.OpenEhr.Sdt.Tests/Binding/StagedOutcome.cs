// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>A staged document rendered as lines, or the refusal; and the call's budget.</summary>
internal sealed record StagedOutcome(SdtIssue? Issue, string[]? Lines, SdtLedger Ledger)
{
    public string[] Accepted()
    {
        Issue.ShouldBeNull();
        return Lines.ShouldNotBeNull();
    }

    public SdtIssue Refused()
    {
        Lines.ShouldBeNull();
        return Issue.ShouldNotBeNull();
    }
}
