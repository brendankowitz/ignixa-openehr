// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Raised inside the AQL compiler and result materializer when a query or its result is outside what the SQL Server
/// executor supports. <see cref="SqlServerAqlExecutor"/> is the only catcher and turns the message into
/// <c>AqlExecutionResult.NotSupported</c>; the exception never leaves the executor.
/// </summary>
// An internal control-flow signal that never crosses the assembly boundary (see the remarks), so the public-exception
// convention does not apply.
#pragma warning disable CA1064
internal sealed class AqlNotSupportedException(string message) : Exception(message);
#pragma warning restore CA1064
