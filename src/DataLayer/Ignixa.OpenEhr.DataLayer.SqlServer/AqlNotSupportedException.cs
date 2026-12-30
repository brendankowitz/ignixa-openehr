// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Raised inside the AQL compiler and result materializer when a query or its result is outside what the SQL Server
/// executor supports. <see cref="SqlServerAqlExecutor"/> is the only catcher and turns the message into
/// <c>AqlExecutionResult.NotSupported</c>; the exception never leaves the executor.
/// </summary>
// An internal control-flow signal that never crosses the assembly boundary (see the remarks), so the public-exception
// convention does not apply.
#pragma warning disable CA1064
internal sealed class AqlNotSupportedException(AqlUnsupportedReason reasonCode, string message, AqlFeature? feature = null)
    : Exception(message)
{
    /// <summary>
    /// Gets the kind of construct refused, which the caller is told; <see cref="AqlUnsupportedReason.Unspecified"/> only
    /// for a result limit, which has its own answer.
    /// </summary>
    public AqlUnsupportedReason ReasonCode { get; } = reasonCode;

    /// <summary>Gets the first unsupported feature, or <see langword="null"/> when the refusal is not about a feature.</summary>
    public AqlFeature? Feature { get; } = feature;

    /// <summary>
    /// Gets a value indicating whether the caller may be told <see cref="Feature"/>. Set for a feature the executor
    /// does not support at all, and for an operation on a whole RM object or structured value. A supported feature refused
    /// for another reason stays private, because its name alone would mislead.
    /// </summary>
    public bool IsFeaturePublic { get; init; }

    /// <summary>Gets a value indicating whether the result is above the configured row or byte limit.</summary>
    public bool IsResultLimit { get; init; }
}
#pragma warning restore CA1064
