// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// Reads a database provider's error numbers from its exception, for hosts whose provider keeps them outside
/// <see cref="DbException.ErrorCode"/> (SqlClient's <c>SqlException.Errors</c>, say). The Api references no provider, so
/// the host that composes one registers its describer; without one, <see cref="ExceptionDescription"/> uses
/// <see cref="DbException.ErrorCode"/>.
/// </summary>
/// <remarks>
/// The numbers are what may be logged of a database failure: an implementation must not return anything derived from
/// the exception's message, which can name the server, database or login.
/// </remarks>
public interface IDatabaseErrorDescriber
{
    /// <summary>The provider's error numbers for <paramref name="exception"/>, in the provider's order.</summary>
    IReadOnlyList<int> ErrorNumbers(DbException exception);
}
