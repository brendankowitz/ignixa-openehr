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
    private readonly int _maxAttributes = 1_000_000;
    private readonly int _maxTextNodes = 2_000_000;

    /// <summary>The defaults: 50 MiB, a million elements, a million XML attributes and two million text nodes.</summary>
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

    /// <summary>
    /// The most XML attributes a document may contain, namespace declarations included. Defaults to 1,000,000, above the one or
    /// two a canonical XML element carries on average. A single element may carry at most 64, which is not configurable.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxAttributes
    {
        get => _maxAttributes;
        init => _maxAttributes = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum attribute count must be positive.");
    }

    /// <summary>
    /// The most text, CDATA and whitespace nodes a document may contain (as the parser reports them, before adjacent ones are
    /// merged). Defaults to 2,000,000: an indented document has about one whitespace node per element besides its text.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public int MaxTextNodes
    {
        get => _maxTextNodes;
        init => _maxTextNodes = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum text node count must be positive.");
    }
}
