// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Domain.Tags;

/// <summary>
/// The outcome of an <see cref="IItemTagStore"/> operation: the tags, or why the store did not apply the operation.
/// The failures are checked in the order EHR, then target, then key.
/// </summary>
public abstract record ItemTagResult
{
    // Closed hierarchy: only the nested records derive from this type.
    private ItemTagResult()
    {
    }

    /// <summary>
    /// The operation applied. <paramref name="Records"/> is an immutable copy of the list given on construction, so no
    /// cast of it reaches mutable storage; what it holds depends on the operation (see <see cref="IItemTagStore"/>).
    /// </summary>
    public sealed record TagList(IReadOnlyList<ItemTagRecord> Records) : ItemTagResult
    {
        /// <summary>Gets the tags.</summary>
        public IReadOnlyList<ItemTagRecord> Records { get; } = Records.ToImmutableArray();
    }

    /// <summary>The EHR does not exist in the tenant.</summary>
    public sealed record EhrNotFound : ItemTagResult;

    /// <summary>
    /// The EHR has no versioned object of the target's kind with the target's uid, or, for a version target, that object
    /// has no such version.
    /// </summary>
    public sealed record TargetNotFound : ItemTagResult;

    /// <summary>A delete named a key that none of the target's tags has.</summary>
    public sealed record KeyNotFound : ItemTagResult;
}
