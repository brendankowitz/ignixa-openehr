// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Matches a node whose <c>name/value</c> equals <see cref="Value"/> ordinally. Written as
/// <c>name/value='...'</c>, or as the quoted text after a node id in the <c>[at0001,'...']</c> shorthand.
/// <see cref="Value"/> is unescaped (<c>\'</c>, <c>\"</c> and <c>\\</c>).
/// </summary>
public sealed class NameValuePredicate : ArchetypePathPredicate
{
    internal NameValuePredicate(string value, ArchetypePathSpan span)
        : base(span)
    {
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => $"name/value='{Value}'";
}
