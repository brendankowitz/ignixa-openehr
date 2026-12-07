// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Finds the YAML position of any node read from YAML (null values included) by its JSON Pointer.</summary>
internal sealed class SourcePositions(PositionNode root)
{
    public NodePosition? Find(string pointer)
    {
        PositionNode? current = root;
        foreach (var segment in JsonPointerText.Segments(pointer))
        {
            current = current.Child(segment);
            if (current is null)
            {
                return null;
            }
        }

        return current.Position;
    }

    /// <summary>
    /// Returns the anchor of <paramref name="pointer"/>, or of its nearest existing ancestor when the
    /// node does not exist (a missing key is reported at the object that should contain it).
    /// </summary>
    public TextPosition Locate(string pointer)
    {
        var current = root;
        foreach (var segment in JsonPointerText.Segments(pointer))
        {
            if (current.Child(segment) is not { } child)
            {
                break;
            }

            current = child;
        }

        return current.Position.Anchor;
    }
}
