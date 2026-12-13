// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// xUnit discovery for the SQL Server test assembly. The portable contract suites carry plain <c>[Fact]</c> and
/// <c>[Theory]</c> attributes that this assembly cannot change, so when SQL Server is not configured every test a
/// <see cref="OpenEhrStoreContractTestBase"/> subclass inherits is discovered as a skipped test with the reason; it is
/// neither run (it would fail in the fixture or pass vacuously) nor omitted. Every other test, and every test when
/// SQL Server is configured, is discovered by stock xUnit.
/// </summary>
/// <param name="assemblyInfo">The test assembly.</param>
/// <param name="sourceProvider">The source information provider of the runner.</param>
/// <param name="diagnosticMessageSink">The sink for diagnostic messages.</param>
/// <param name="skipReason">The reason to skip contract tests with, or <see langword="null"/> when SQL Server is configured.</param>
public sealed class SqlServerTestFrameworkDiscoverer(
    IAssemblyInfo assemblyInfo,
    ISourceInformationProvider sourceProvider,
    IMessageSink diagnosticMessageSink,
    string? skipReason)
    : XunitTestFrameworkDiscoverer(assemblyInfo, sourceProvider, diagnosticMessageSink)
{
    private readonly string? _skipReason = skipReason;

    protected override bool FindTestsForMethod(
        ITestMethod testMethod,
        bool includeSourceInformation,
        IMessageBus messageBus,
        ITestFrameworkDiscoveryOptions discoveryOptions)
    {
        if (_skipReason is null || !IsContractTestWithoutSkip(testMethod))
        {
            return base.FindTestsForMethod(testMethod, includeSourceInformation, messageBus, discoveryOptions);
        }

#pragma warning disable CA2000 // The discovery message bus owns and disposes the reported test case.
        var skipped = new SkippedSqlServerTestCase(
            DiagnosticMessageSink,
            discoveryOptions.MethodDisplayOrDefault(),
            discoveryOptions.MethodDisplayOptionsOrDefault(),
            testMethod,
            _skipReason);
#pragma warning restore CA2000
        return ReportDiscoveredTestCase(skipped, includeSourceInformation, messageBus);
    }

    // A method with a skip of its own, or an unusual attribute set, keeps stock discovery (and its own reason or error).
    private static bool IsContractTestWithoutSkip(ITestMethod testMethod)
    {
        IAttributeInfo[] facts = [.. testMethod.Method.GetCustomAttributes(typeof(FactAttribute))];
        return facts is [var fact]
            && fact.GetNamedArgument<string>(nameof(FactAttribute.Skip)) is null
            && testMethod.TestClass.Class is IReflectionTypeInfo { Type: var type }
            && typeof(OpenEhrStoreContractTestBase).IsAssignableFrom(type);
    }
}
