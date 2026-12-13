// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Shared prefixes. Neither descent nor measuring an issue copies the accumulated path.</summary>
internal sealed class DiagnosticPath
{
    private readonly DiagnosticPath? _parent;
    private readonly string _prefix;
    private readonly DiagnosticField _field;
    private readonly string _suffix;

    private DiagnosticPath(DiagnosticPath? parent, string prefix, DiagnosticField field, string suffix)
    {
        _parent = parent;
        _prefix = prefix;
        _field = field;
        _suffix = suffix;
        Length = (parent?.Length ?? 0) + prefix.Length + field.Length + suffix.Length;
    }

    public static DiagnosticPath Root { get; } = new(null, "/", default, "");

    public long Length { get; }

    public static DiagnosticPath Field(ReadOnlyMemory<char> value) => new(null, "", DiagnosticField.Excerpt(value), "");

    public DiagnosticPath Child(string name) => Child(name.AsMemory());

    public DiagnosticPath Child(ReadOnlyMemory<char> name) => new(this, this == Root ? "" : "/", DiagnosticField.Excerpt(name), "");

    public DiagnosticPath Predicate(string id) => new(this, "[", DiagnosticField.Excerpt(id.AsMemory()), "]");

    public DiagnosticPath Position(int index) => new(this, "[", DiagnosticField.Number(index), "]");

    public DiagnosticPath Suffix(ReadOnlyMemory<char> suffix) => new(this, "", DiagnosticField.Excerpt(suffix), "");

    public bool SameLocation(DiagnosticPath other, Action<long> spendWork)
    {
        DiagnosticPath? left = this, right = other;
        while (left != right)
        {
            if (left is null || right is null || left._prefix != right._prefix || left._suffix != right._suffix
                || !left._field.SameValue(right._field, spendWork))
            {
                return false;
            }

            left = left._parent;
            right = right._parent;
        }

        return true;
    }

    internal void Write(Span<char> destination)
    {
        for (DiagnosticPath? node = this; node is not null; node = node._parent)
        {
            int offset = (int)(node._parent?.Length ?? 0);
            node._prefix.CopyTo(destination[offset..]);
            offset += node._prefix.Length;
            node._field.Write(destination[offset..]);
            node._suffix.CopyTo(destination[(offset + node._field.Length)..]);
        }
    }
}
