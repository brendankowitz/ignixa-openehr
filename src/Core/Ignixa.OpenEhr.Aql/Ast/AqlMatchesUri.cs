// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// <c>path MATCHES {uri}</c>: true when the value is in the terminology subset the URI names, such as
/// <c>terminology://snomed-ct/hierarchy?rootConceptId=50043002</c>. The URI is a scheme (a letter, then letters,
/// digits, '+', '.', or '-'), a colon, and at least one further character; it holds no whitespace or '}', so it
/// renders unquoted and reads back whole.
/// </summary>
public sealed class AqlMatchesUri : AqlCondition
{
    public AqlMatchesUri(AqlIdentifiedPath left, string uri, AqlPosition position)
        : base(position)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (!AqlSyntax.IsMatchesUri(uri))
        {
            throw new ArgumentException($"'{uri}' is not a MATCHES URI: a scheme, ':', then text without whitespace or '}}'.", nameof(uri));
        }

        Left = left;
        Uri = uri;
    }

    public AqlIdentifiedPath Left { get; }

    public string Uri { get; }

    internal override string Render() => $"{Left} MATCHES {{{Uri}}}";
}
