// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Reads the schema ledger of the SQL Server database the host's authority uses, without writing to it. The host uses
/// <see cref="SchemaProbe.ProbeAsync"/> on the configured connection string; it is a delegate because probing is I/O
/// against a database the composition tests do not have.
/// </summary>
internal delegate Task<SchemaProbeResult> SqlSchemaProbe(CancellationToken cancellationToken);
