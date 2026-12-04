// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// An immutable location in a canonical JSON document, linked to its parent so descending costs one small
/// allocation and the JSONPath-like text (<c>$.content[0].data</c>, <c>$.details['en']</c>) is built only
/// when an error is reported.
/// </summary>
internal sealed class RmJsonPath
{
    private readonly RmJsonPath? _parent;
    private readonly string? _name;
    private readonly int _index;
    private readonly bool _isKey;

    private RmJsonPath(RmJsonPath? parent, string? name, int index, bool isKey)
    {
        _parent = parent;
        _name = name;
        _index = index;
        _isKey = isKey;
    }

    public static RmJsonPath Root { get; } = new(null, null, -1, false);

    /// <summary>An object property: <c>.name</c>, or <c>['name']</c> when the name is not a plain identifier.</summary>
    public RmJsonPath Property(string name) => new(this, name, -1, false);

    /// <summary>An array element: <c>[index]</c>.</summary>
    public RmJsonPath Index(int index) => new(this, null, index, false);

    /// <summary>A <c>Hash</c> entry, always in bracket form: <c>['key']</c>.</summary>
    public RmJsonPath Key(string key) => new(this, key, -1, true);

    public override string ToString()
    {
        var segments = new Stack<RmJsonPath>();
        for (var node = this; node._parent is not null; node = node._parent)
        {
            segments.Push(node);
        }

        var text = new StringBuilder("$");
        foreach (var segment in segments)
        {
            segment.Append(text);
        }

        return text.ToString();
    }

    private static bool IsIdentifier(string name) =>
        name.Length > 0
        && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private void Append(StringBuilder text)
    {
        if (_name is null)
        {
            text.Append('[').Append(_index.ToString(CultureInfo.InvariantCulture)).Append(']');
        }
        else if (!_isKey && IsIdentifier(_name))
        {
            text.Append('.').Append(_name);
        }
        else
        {
            text.Append("['").Append(_name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)).Append("']");
        }
    }
}
