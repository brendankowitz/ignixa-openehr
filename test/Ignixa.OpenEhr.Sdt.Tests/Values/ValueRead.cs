// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>The outcome of reading one value: the RM value or the refusal, the warnings, and the call's budget.</summary>
internal sealed record ValueRead(object? Value, SdtIssue? Issue, IReadOnlyList<SdtIssue> Warnings, SdtLedger Ledger)
{
    /// <summary>Returns the value's canonical JSON, failing with the issue if it was refused.</summary>
    public string Json()
    {
        Issue.ShouldBeNull();
        return ValueHarness.Json(Value.ShouldNotBeNull());
    }

    public SdtIssue Refused()
    {
        Value.ShouldBeNull();
        return Issue.ShouldNotBeNull();
    }
}
