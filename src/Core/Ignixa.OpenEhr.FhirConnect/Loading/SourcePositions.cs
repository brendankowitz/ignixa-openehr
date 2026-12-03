// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Maps the JSON Pointer of every node read from YAML (null values included) to its YAML position.</summary>
internal sealed class SourcePositions(IReadOnlyDictionary<string, NodePosition> positions)
{
    public NodePosition? Find(string pointer) => positions.TryGetValue(pointer, out var position) ? position : null;

    /// <summary>
    /// Returns the anchor of <paramref name="pointer"/>, or of its nearest recorded ancestor when the
    /// node does not exist (a missing key is reported at the object that should contain it).
    /// </summary>
    public TextPosition Locate(string pointer)
    {
        var current = pointer;
        while (true)
        {
            if (positions.TryGetValue(current, out var position))
            {
                return position.Anchor;
            }

            if (current.Length == 0)
            {
                return TextPosition.Start;
            }

            current = JsonPointerText.Parent(current);
        }
    }
}
