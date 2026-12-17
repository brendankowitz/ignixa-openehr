// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Budgets for reading canonical XML, which is untrusted input. Element nesting is fixed at 256 levels (the root is
/// level 1) and is not configurable. Immutable; <see cref="Default"/> is shared.
/// </summary>
public sealed class OpenEhrXmlReaderOptions
{
    private readonly long _maxDocumentSize = 50 * 1024 * 1024;
    private readonly int _maxElements = 1_000_000;

    /// <summary>The defaults: 50 MiB and one million elements.</summary>
    public static OpenEhrXmlReaderOptions Default { get; } = new();

    /// <summary>
    /// The largest document read: characters for <see cref="string"/> input, bytes for <see cref="Stream"/> input.
    /// Defaults to 50 MiB (52,428,800).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public long MaxDocumentSize
    {
        get => _maxDocumentSize;
        init => _maxDocumentSize = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum document size must be positive.");
    }

    /// <summary>The most elements a document may contain, in any namespace. Defaults to 1,000,000.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxElements
    {
        get => _maxElements;
        init => _maxElements = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum element count must be positive.");
    }
}
