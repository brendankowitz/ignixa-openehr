// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>One embedded, ordered schema migration script.</summary>
/// <param name="Version">The schema version the script produces; versions start at 1 and are contiguous.</param>
/// <param name="Name">The descriptive part of the resource name, recorded in the deployment ledger.</param>
/// <param name="Script">A single T-SQL batch without <c>GO</c> separators.</param>
internal sealed record SchemaMigration(int Version, string Name, string Script);
