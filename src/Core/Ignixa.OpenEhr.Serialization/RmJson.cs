// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>Constants shared by the canonical JSON writer and reader.</summary>
internal static class RmJson
{
    /// <summary>The property carrying an object's RM type name.</summary>
    public const string TypeProperty = "_type";

    /// <summary>
    /// Maximum JSON nesting (objects, arrays and hashes each count one level) read or written. Far above
    /// real compositions (a few dozen levels), and low enough that recursion cannot overflow the stack.
    /// </summary>
    public const int MaxDepth = 256;
}
