// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Context;

namespace Ignixa.OpenEhr.Sdt.Tests.Context;

/// <summary>The outcome of resolving one document's context: rendered defaults and warnings, or the refusal.</summary>
internal sealed record ContextOutcome(string[]? Lines, string[] Warnings, SdtIssue? Issue, SdtContextPlan? Plan, CountingClock Clock)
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
