// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

/// <summary>An opaque, builder-local binding. All assignments using this handle stay inside its occurrence.</summary>
public sealed class OccurrenceHandle
{
    internal OccurrenceHandle(ArchetypePath path, OccurrenceKey? key)
    {
        Path = path;
        Key = key;
    }

    /// <summary>The absolute path requested by the caller.</summary>
    public ArchetypePath Path { get; }

    internal OccurrenceKey? Key { get; }
}
