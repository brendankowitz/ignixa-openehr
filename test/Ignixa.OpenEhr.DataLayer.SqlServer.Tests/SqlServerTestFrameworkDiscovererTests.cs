// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Xunit.Abstractions;
using Xunit.Sdk;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class SqlServerTestFrameworkDiscovererTests
{
    private const string Reason = "SQL Server is not configured; set IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION to run.";

    [Fact]
    public void GivenSqlServerNotConfigured_WhenDiscoveringAContractSuite_ThenEveryInheritedTestIsSkippedWithTheReason()
    {
        IReadOnlyList<ITestCase> cases = Discover(typeof(SqlServerDiscoveryHarnessSuite), Reason);

        SkipReasons(cases).ShouldBe(
            [
                (nameof(SqlServerDiscoveryHarnessSuite.GivenInheritedFact_WhenRun_ThenItNeverRuns), Reason),
                (nameof(SqlServerDiscoveryHarnessSuite.GivenInheritedTheory_WhenRun_ThenItNeverRuns), Reason),
                (nameof(SqlServerDiscoveryHarnessSuite.GivenFactSkippedByItself_WhenRun_ThenItNeverRuns), SqlServerDiscoveryHarnessSuite.OwnSkipReason),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void GivenSqlServerNotConfigured_WhenDiscoveringAClassThatIsNotAContractSuite_ThenItsTestsAreNotSkipped()
    {
        IReadOnlyList<ITestCase> cases = Discover(typeof(SqlServerDiscoveryHarnessUnrelatedTests), Reason);

        SkipReasons(cases).ShouldBe([(nameof(SqlServerDiscoveryHarnessUnrelatedTests.GivenUnrelatedFact_WhenRun_ThenItNeverRuns), null)]);
    }

    [Fact]
    public void GivenSqlServerConfigured_WhenDiscoveringAContractSuite_ThenOnlyTheTestSkippedByItselfIsSkipped()
    {
        IReadOnlyList<ITestCase> cases = Discover(typeof(SqlServerDiscoveryHarnessSuite), skipReason: null);

        // The theory is discovered as it is by stock xUnit: one case per inline data row.
        SkipReasons(cases).ShouldBe(
            [
                (nameof(SqlServerDiscoveryHarnessSuite.GivenInheritedFact_WhenRun_ThenItNeverRuns), null),
                (nameof(SqlServerDiscoveryHarnessSuite.GivenInheritedTheory_WhenRun_ThenItNeverRuns), null),
                (nameof(SqlServerDiscoveryHarnessSuite.GivenFactSkippedByItself_WhenRun_ThenItNeverRuns), SqlServerDiscoveryHarnessSuite.OwnSkipReason),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void GivenASkippedContractTest_WhenRestoredFromItsSerializedForm_ThenItIsStillSkippedWithTheReason()
    {
        ITestCase skipped = Discover(typeof(SqlServerDiscoveryHarnessSuite), Reason)
            .Single(c => c.TestMethod.Method.Name == nameof(SqlServerDiscoveryHarnessSuite.GivenInheritedFact_WhenRun_ThenItNeverRuns));

        // The VSTest adapter serializes discovered cases and restores them through the parameterless constructor.
        var data = new InMemorySerializationInfo();
        ((IXunitSerializable)skipped).Serialize(data);
        var restored = (IXunitSerializable)Activator.CreateInstance(skipped.GetType())!;
        restored.Deserialize(data);

        ((ITestCase)restored).SkipReason.ShouldBe(Reason);
    }

    [Fact]
    public void GivenTheSqlServerTestAssembly_WhenReadingItsTestFramework_ThenItIsTheSqlServerTestFramework()
    {
        IAssemblyInfo assembly = Reflector.Wrap(typeof(SqlServerTestFrameworkDiscovererTests).Assembly);

        IAttributeInfo framework = assembly.GetCustomAttributes(typeof(TestFrameworkAttribute)).ShouldHaveSingleItem();

        framework.GetConstructorArguments().ShouldBe(
            [typeof(SqlServerTestFramework).FullName, typeof(SqlServerTestFramework).Assembly.GetName().Name]);
    }

    private static (string Method, string? SkipReason)[] SkipReasons(IEnumerable<ITestCase> cases) =>
        [.. cases.Select(c => (c.TestMethod.Method.Name, c.SkipReason)).Distinct()];

    private static IReadOnlyList<ITestCase> Discover(Type type, string? skipReason)
    {
        using var source = new NoSourceInformationProvider();
        using var discoverer = new SqlServerTestFrameworkDiscoverer(
            Reflector.Wrap(type.Assembly),
            source,
            new NullMessageSink(),
            skipReason);
        var sink = new CollectingSink();

        discoverer.Find(type.FullName!, includeSourceInformation: false, sink, new DefaultDiscoveryOptions());

        sink.Completed.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("discovery did not complete");
        return sink.Cases;
    }

    private sealed class CollectingSink : LongLivedMarshalByRefObject, IMessageSink
    {
        private readonly List<ITestCase> _cases = [];

        public ManualResetEventSlim Completed { get; } = new(initialState: false);

        public IReadOnlyList<ITestCase> Cases => _cases;

        public bool OnMessage(IMessageSinkMessage message)
        {
            if (message is ITestCaseDiscoveryMessage discovered)
            {
                _cases.Add(discovered.TestCase);
            }
            else if (message is IDiscoveryCompleteMessage)
            {
                Completed.Set();
            }

            return true;
        }
    }

    private sealed class NoSourceInformationProvider : LongLivedMarshalByRefObject, ISourceInformationProvider
    {
        public ISourceInformation GetSourceInformation(ITestCase testCase) => null!;

        public void Dispose()
        {
        }
    }

    // Every option unset, so the discoverer applies its defaults.
    private sealed class DefaultDiscoveryOptions : LongLivedMarshalByRefObject, ITestFrameworkDiscoveryOptions
    {
        public TValue GetValue<TValue>(string name) => default!;

        public void SetValue<TValue>(string name, TValue value)
        {
        }
    }

    // Keeps values as they are given, so nested serializable values round-trip as the same objects.
    private sealed class InMemorySerializationInfo : IXunitSerializationInfo
    {
        private readonly Dictionary<string, object?> _values = [];

        public void AddValue(string key, object? value, Type? type = null) => _values[key] = value;

        public object? GetValue(string key, Type type) => _values[key];

        public T GetValue<T>(string key) => (T)_values[key]!;
    }
}
