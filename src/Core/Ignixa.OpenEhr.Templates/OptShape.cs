// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The child element names an OPT type allows: single-valued names may occur at most once; repeated
/// names (including content the parser deliberately skips) may occur any number of times.
/// </summary>
internal sealed class OptShape
{
    private readonly Dictionary<string, bool> _repeatable = new(StringComparer.Ordinal);

    public OptShape(IEnumerable<string> single, IEnumerable<string>? repeated = null, IEnumerable<string>? skipped = null)
    {
        foreach (var name in single)
        {
            _repeatable.Add(name, false);
        }

        foreach (var name in (repeated ?? []).Concat(skipped ?? []))
        {
            _repeatable.Add(name, true);
        }
    }

    /// <summary>Returns a shape with this shape's names plus the given ones.</summary>
    public OptShape With(IEnumerable<string> single, IEnumerable<string>? repeated = null, IEnumerable<string>? skipped = null)
    {
        var shape = new OptShape(single, repeated, skipped);
        foreach (var (name, many) in _repeatable)
        {
            shape._repeatable.Add(name, many);
        }

        return shape;
    }

    public bool TryGet(string name, out bool repeated) => _repeatable.TryGetValue(name, out repeated);
}
