// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>How a contract test changes a write's content uid after the write was built, so it no longer is the version uid.</summary>
public enum ContentUidChange
{
    /// <summary>The uid of the same trunk version of another versioned object.</summary>
    AnotherObjectsVersion,

    /// <summary>The uid of the version the write follows (an update that was not restamped).</summary>
    PrecedingVersion,

    /// <summary>No uid at all.</summary>
    Removed,

    /// <summary>A HIER_OBJECT_ID whose value is the version uid's text: the right text, but not an OBJECT_VERSION_ID.</summary>
    HierObjectIdWithTheVersionUidText,
}
