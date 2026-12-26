// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The ids of one EHR seeded by <see cref="PurgeTestDatabase.SeedEhrAsync"/>, new unless given.</summary>
internal sealed class PurgeSeed
{
    public Guid EhrId { get; } = Guid.NewGuid();

    public Guid StatusUid { get; } = Guid.NewGuid();

    public Guid DirectoryUid { get; } = Guid.NewGuid();

    /// <summary>The composition that precedes <see cref="CompositionUid"/> in the shared contribution.</summary>
    public Guid BeforeUid { get; } = Guid.NewGuid();

    public Guid CompositionUid { get; } = Guid.NewGuid();

    /// <summary>The composition that follows <see cref="CompositionUid"/> in the shared contribution.</summary>
    public Guid AfterUid { get; } = Guid.NewGuid();

    public Guid SharedContributionUid { get; } = Guid.NewGuid();

    public Guid UpdateContributionUid { get; } = Guid.NewGuid();

    public Guid DeleteContributionUid { get; } = Guid.NewGuid();
}
