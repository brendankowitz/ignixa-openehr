// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain.Queries;

/// <summary>
/// The qualified name of a stored query, <c>[{namespace}::]{query-name}</c> (ITS-REST Definition API). The
/// <c>query-name</c> and the optional <c>namespace</c> (a reverse domain name such as <c>org.openehr</c>) are one or more
/// ASCII letters, digits, <c>_</c>, <c>.</c> or <c>-</c> each, the text has at most one <c>::</c>, and the whole text is at
/// most <see cref="MaxLength"/> characters. A <c>query-name</c> of <c>aql</c> (any case) is reserved for the ad-hoc query
/// route and is refused in every namespace.
/// </summary>
/// <remarks>
/// The text is kept exactly as given, and names compare ordinally: <c>org.openehr::Compositions</c> and
/// <c>org.openehr::compositions</c> are different queries. A parsed name is valid, so it never needs checking again.
/// </remarks>
public sealed class QualifiedQueryName : IEquatable<QualifiedQueryName>
{
    /// <summary>The longest <see cref="Value"/>, in characters.</summary>
    public const int MaxLength = 255;

    private const string NamespaceSeparator = "::";
    private const string ReservedName = "aql";

    private QualifiedQueryName(string value, string? @namespace, string name)
    {
        Value = value;
        Namespace = @namespace;
        Name = name;
    }

    /// <summary>Gets the canonical text, <c>[{namespace}::]{query-name}</c>, as parsed.</summary>
    public string Value { get; }

    /// <summary>Gets the namespace, or null when the name has none.</summary>
    public string? Namespace { get; }

    /// <summary>Gets the query name, without its namespace.</summary>
    public string Name { get; }

    /// <summary>Parses <paramref name="text"/> as a qualified query name.</summary>
    /// <returns>True, with the name, when the text is valid; otherwise false and null.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out QualifiedQueryName? name)
    {
        name = null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength)
        {
            return false;
        }

        // Both parts reject ':', so a second separator (or a lone colon) makes the part invalid.
        int separator = text.IndexOf(NamespaceSeparator, StringComparison.Ordinal);
        string? queryNamespace = separator < 0 ? null : text[..separator];
        string queryName = separator < 0 ? text : text[(separator + NamespaceSeparator.Length)..];
        if ((queryNamespace is not null && !IsPart(queryNamespace))
            || !IsPart(queryName)
            || string.Equals(queryName, ReservedName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        name = new QualifiedQueryName(text, queryNamespace, queryName);
        return true;
    }

    /// <summary>Parses <paramref name="text"/> as a qualified query name.</summary>
    /// <exception cref="FormatException"><paramref name="text"/> is null or not a valid qualified query name.</exception>
    public static QualifiedQueryName Parse(string? text) =>
        TryParse(text, out QualifiedQueryName? name)
            ? name
            : throw new FormatException("The qualified query name is not valid.");

    /// <inheritdoc />
    public bool Equals(QualifiedQueryName? other) => other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as QualifiedQueryName);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <summary>Returns <see cref="Value"/>.</summary>
    public override string ToString() => Value;

    private static bool IsPart(string part) => part.Length > 0 && part.All(IsPartCharacter);

    private static bool IsPartCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-';
}
