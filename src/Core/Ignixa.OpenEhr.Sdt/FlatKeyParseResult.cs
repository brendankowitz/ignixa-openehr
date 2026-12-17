// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The outcome of <see cref="FlatKeyParser.Parse"/>: either a key, or exactly one positioned
/// <see cref="SdtIssueSeverity.Error"/> issue with a fixed message.
/// </summary>
public sealed record FlatKeyParseResult
{
    internal FlatKeyParseResult(FlatKeyExpression expression)
    {
        Expression = expression;
    }

    internal FlatKeyParseResult(SdtIssue issue)
    {
        Issue = issue;
    }

    /// <summary>Gets the parsed key, or <see langword="null"/> when the text was refused.</summary>
    public FlatKeyExpression? Expression { get; }

    /// <summary>Gets the reason the text was refused, or <see langword="null"/> on success.</summary>
    public SdtIssue? Issue { get; }

    /// <summary>Gets a value indicating whether the text parsed.</summary>
    [MemberNotNullWhen(true, nameof(Expression))]
    [MemberNotNullWhen(false, nameof(Issue))]
    public bool IsSuccess => Expression is not null;
}
