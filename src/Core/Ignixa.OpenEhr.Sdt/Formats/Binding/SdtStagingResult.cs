// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>The outcome of staging a document: the staged document, or the one refusal; and what the call spent.</summary>
internal sealed record SdtStagingResult
{
    public SdtStagingResult(SdtStagedDocument document, SdtLedger ledger)
    {
        Document = document;
        Ledger = ledger;
    }

    public SdtStagingResult(SdtIssue issue, SdtLedger ledger)
    {
        Issue = issue;
        Ledger = ledger;
    }

    /// <summary>Gets the staged document, or <see langword="null"/> when the document was refused.</summary>
    public SdtStagedDocument? Document { get; }

    /// <summary>Gets the refusal, or <see langword="null"/> on success.</summary>
    public SdtIssue? Issue { get; }

    /// <summary>Gets the call's budget, with what it spent.</summary>
    public SdtLedger Ledger { get; }

    [MemberNotNullWhen(true, nameof(Document))]
    [MemberNotNullWhen(false, nameof(Issue))]
    public bool IsSuccess => Document is not null;
}
