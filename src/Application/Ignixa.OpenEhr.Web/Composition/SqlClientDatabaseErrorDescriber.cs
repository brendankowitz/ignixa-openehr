// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.Common;
using Ignixa.OpenEhr.Api.Errors;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// The SQL Server error numbers of a <see cref="SqlException"/> (one per error, <see cref="SqlError.Number"/>), whose
/// <see cref="DbException.ErrorCode"/> is only its HRESULT; another provider's exception gives its
/// <see cref="DbException.ErrorCode"/>.
/// </summary>
internal sealed class SqlClientDatabaseErrorDescriber : IDatabaseErrorDescriber
{
    /// <inheritdoc />
    public IReadOnlyList<int> ErrorNumbers(DbException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is SqlException sql
            ? [.. sql.Errors.Cast<SqlError>().Select(error => error.Number)]
            : [exception.ErrorCode];
    }
}
