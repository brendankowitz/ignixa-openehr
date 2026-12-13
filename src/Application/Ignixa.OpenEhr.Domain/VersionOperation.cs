// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain;

/// <summary>What a committed version does to its versioned object.</summary>
public enum VersionOperation
{
    /// <summary>Creates version 1 of a new versioned object.</summary>
    Create = 1,

    /// <summary>Adds a version carrying new content.</summary>
    Update = 2,

    /// <summary>Adds a version with no content, marking the object deleted.</summary>
    Delete = 3,
}
