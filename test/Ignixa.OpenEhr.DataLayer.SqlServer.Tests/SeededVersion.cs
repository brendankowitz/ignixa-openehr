// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>One <c>dbo.ObjectVersion</c> row to seed.</summary>
internal sealed record SeededVersion(
    Guid ObjectUid,
    int TrunkVersion,
    string VersionUid,
    string? PrecedingVersionUid,
    Guid ContributionUid,
    int ContributionOrdinal,
    string AuditJson,
    string LifecycleState,
    DateTimeOffset TimeCommitted,
    string? DataJson,
    bool IsLatest);
