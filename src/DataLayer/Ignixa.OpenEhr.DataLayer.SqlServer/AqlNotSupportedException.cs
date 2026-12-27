// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Raised inside the AQL compiler and result materializer when a query or its result is outside what the SQL Server
/// executor supports. <see cref="SqlServerAqlExecutor"/> is the only catcher and turns the message into
/// <c>AqlExecutionResult.NotSupported</c>; the exception never leaves the executor.
/// </summary>
// An internal control-flow signal that never crosses the assembly boundary (see the remarks), so the public-exception
// convention does not apply.
#pragma warning disable CA1064
internal sealed class AqlNotSupportedException(string message, AqlFeature? feature = null) : Exception(message)
{
    /// <summary>Gets the first unsupported feature, or <see langword="null"/> when the refusal is not about a feature.</summary>
    public AqlFeature? Feature { get; } = feature;

    /// <summary>
    /// Gets a value indicating whether the caller may be told <see cref="Feature"/>. Only the refusal of an operation on a
    /// whole RM object or structured value sets it: the same feature refused for another reason stays private.
    /// </summary>
    public bool IsFeaturePublic { get; init; }

    /// <summary>Gets a value indicating whether the result is above the configured row or byte limit.</summary>
    public bool IsResultLimit { get; init; }
}
#pragma warning restore CA1064
