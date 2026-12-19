// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The outcome of <see cref="FlatIdentifierListParser.Parse"/>: either an identifier list, or exactly one positioned
/// <see cref="SdtIssueSeverity.Error"/> issue with a fixed message.
/// </summary>
public sealed record FlatIdentifierListParseResult
{
    internal FlatIdentifierListParseResult(FlatIdentifierList list)
    {
        List = list;
    }

    internal FlatIdentifierListParseResult(SdtIssue issue)
    {
        Issue = issue;
    }

    /// <summary>Gets the parsed list, or <see langword="null"/> when the text was refused.</summary>
    public FlatIdentifierList? List { get; }

    /// <summary>Gets the reason the text was refused, or <see langword="null"/> on success.</summary>
    public SdtIssue? Issue { get; }

    /// <summary>Gets a value indicating whether the text parsed.</summary>
    [MemberNotNullWhen(true, nameof(List))]
    [MemberNotNullWhen(false, nameof(Issue))]
    public bool IsSuccess => List is not null;
}
