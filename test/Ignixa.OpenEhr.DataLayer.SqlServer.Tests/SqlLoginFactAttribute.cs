// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A fact that runs as a restricted SQL login it creates. It is skipped, with the reason, when SQL Server is not configured or
/// the test connection is not SQL authentication and not opted in; the server's capabilities are checked when it runs. See
/// <see cref="SqlLoginSupport"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class SqlLoginFactAttribute : FactAttribute
{
    public SqlLoginFactAttribute()
    {
        Skip = SqlLoginSupport.DisabledReason();
    }
}
