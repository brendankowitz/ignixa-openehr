// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: Xunit.TestFramework(
    "Ignixa.OpenEhr.DataLayer.SqlServer.Tests.SqlServerTestFramework",
    "Ignixa.OpenEhr.DataLayer.SqlServer.Tests")]

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The xUnit framework of the SQL Server test assembly: stock xUnit, with discovery that skips the inherited portable
/// contract tests while SQL Server is not configured (see <see cref="SqlServerTestFrameworkDiscoverer"/>).
/// </summary>
/// <param name="messageSink">The sink for diagnostic messages.</param>
public sealed class SqlServerTestFramework(IMessageSink messageSink) : XunitTestFramework(messageSink)
{
    protected override ITestFrameworkDiscoverer CreateDiscoverer(IAssemblyInfo assemblyInfo) =>
        new SqlServerTestFrameworkDiscoverer(
            assemblyInfo,
            SourceInformationProvider,
            DiagnosticMessageSink,
            new SqlServerFactAttribute().Skip); // the attribute owns the reason; null when SQL Server is configured
}
