// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

public sealed class StoreQueryHandlerTests
{
    private const string Marker = "zqmarker";
    private const string Q = "SELECT e/ehr_id/value FROM EHR e";
    private const string NotSupportedText = "This server's storage does not support stored queries.";

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly TenantId OtherTenant = ApplicationHarness.TenantB;

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero).AddTicks(5678));
    private readonly ScriptedStoredQueryStore _store = new();
    private readonly StoreQueryHandler _handler;

    public StoreQueryHandlerTests()
    {
        _handler = new StoreQueryHandler(_store, _time);
    }

    public static TheoryData<string> InvalidNames() =>
    [
        string.Empty,
        " ",
        "a b",
        "aql",
        "AQL",
        "org.openehr::aql",
        "a/b",
        "::name",
        "ns::",
        "a::b::c",
        "caf\u00E9",
        new string('a', 256),
        $"{Marker} {Marker}",
    ];

    public static TheoryData<string> InvalidVersions() =>
    [
        "1.2.3.4",
        "01",
        "1.02",
        "1.2.03",
        "x",
        "1.0.0-beta",
        "1.0.0+build",
        "-1",
        "1.",
        " ",
        "2147483648",
        Marker,
    ];

    [Fact]
    public async Task GivenAnExactVersion_WhenStoring_ThenTheQueryIsStoredAndViewedWithATruncatedSavedTime()
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync("org.openehr::compositions", "1.2.3", "AQL", Q);

        var saved = new DateTimeOffset(2026, 12, 11, 1, 2, 3, 4, TimeSpan.Zero);
        result.Value.ShouldBe(new StoredQueryView("org.openehr::compositions", "AQL", "1.2.3", saved, Q));
        StoredQueryRecord stored = (await _store.GetAsync(
            Tenant, QualifiedQueryName.Parse("org.openehr::compositions"), QueryVersionPattern.Parse("1.2.3"), CancellationToken.None))
            .ShouldNotBeNull();
        stored.ShouldBe(new StoredQueryRecord(
            QualifiedQueryName.Parse("org.openehr::compositions"), new QueryVersion(1, 2, 3), "AQL", Q, saved));
        stored.Saved.Ticks.ShouldBe(saved.Ticks);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("AQL")]
    [InlineData("aql")]
    [InlineData("Aql")]
    public async Task GivenTheAqlQueryTypeInAnyCaseOrNone_WhenStoring_ThenTheStoredTypeIsAql(string? queryType)
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1.0.0", queryType, Q);

        result.Value.Type.ShouldBe("AQL");
        _store.Adds.Single().QueryType.ShouldBe("AQL");
    }

    [Fact]
    public async Task GivenQueryTextWithCrlfAndNonAscii_WhenStoring_ThenItIsStoredExactly()
    {
        const string text = "SELECT e/ehr_id/value\r\nFROM EHR e\r\nWHERE e/ehr_id/value = 'caf\u00E9 \U0001F600'  ";

        OpenEhrResult<StoredQueryView> result = await StoreAsync("text", "1.0.0", null, text);

        result.Value.Q.ShouldBe(text);
        _store.Adds.Single().Q.ShouldBe(text);
    }

    [Fact]
    public async Task GivenAnExistingNameAndVersion_WhenStoringItAgain_ThenAlreadyExistsAndTheFirstIsKept()
    {
        await StoreAsync("q", "1.0.0", null, "SELECT e/ehr_id/value FROM EHR e LIMIT 1");

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1.0.0", null, "SELECT e/ehr_id/value FROM EHR e LIMIT 2");

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("A stored query with this name and version already exists."));
        (await _store.GetAsync(Tenant, QualifiedQueryName.Parse("q"), QueryVersionPattern.Any, CancellationToken.None))
            .ShouldNotBeNull().Q.ShouldBe("SELECT e/ehr_id/value FROM EHR e LIMIT 1");
        _store.Adds.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenTheSameNameAndVersionInAnotherTenant_WhenStoring_ThenItIsStoredThere()
    {
        await StoreAsync("q", "1.0.0", null, Q);

        OpenEhrResult<StoredQueryView> result = await _handler.HandleAsync(
            new StoreQueryCommand(OtherTenant, "q", "1.0.0", null, Q), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenNoVersion_WhenStoringSeveralTimes_ThenTheVersionsAreOneZeroZeroThenEachNextPatch()
    {
        string[] versions = new string[3];
        for (int i = 0; i < versions.Length; i++)
        {
            versions[i] = (await StoreAsync("q", null, null, Q)).Value.Version;
        }

        versions.ShouldBe(["1.0.0", "1.0.1", "1.0.2"]);
    }

    [Theory]
    [InlineData("", new[] { "1.0.0", "1.0.10", "1.0.9" }, "1.0.11")]
    [InlineData("", new[] { "1.0.0", "2.0.0", "10.0.0", "9.9.9" }, "10.0.1")]
    [InlineData("1", new[] { "1.0.0", "1.2.3", "2.0.0" }, "1.2.4")]
    [InlineData("1", new[] { "1.0.0", "10.0.0" }, "1.0.1")]
    [InlineData("1.0", new[] { "1.0.9", "1.1.0" }, "1.0.10")]
    [InlineData("1.0", new[] { "1.0.9", "1.0.10", "1.0.2" }, "1.0.11")]
    [InlineData("2", new[] { "1.0.0" }, "2.0.0")]
    [InlineData("2.1", new[] { "2.0.5", "2.2.0" }, "2.1.0")]
    [InlineData("0", new string[0], "0.0.0")]
    public async Task GivenAPrefixOrNone_WhenStoring_ThenTheVersionIsTheNextOneOfTheHighestMatching(
        string prefix, string[] existing, string expected)
    {
        foreach (string version in existing)
        {
            (await StoreAsync("q", version, null, Q)).IsSuccess.ShouldBeTrue();
        }

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", prefix, null, Q);

        result.Value.Version.ShouldBe(expected);
    }

    [Fact]
    public async Task GivenOtherNamesAndTenants_WhenStoringWithoutAVersion_ThenOnlyTheSameNameInTheSameTenantCounts()
    {
        await StoreAsync("other", "5.0.0", null, Q);
        await StoreAsync("q::x", "7.0.0", null, Q);
        await _handler.HandleAsync(new StoreQueryCommand(OtherTenant, "q", "9.0.0", null, Q), CancellationToken.None);

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", null, null, Q);

        result.Value.Version.ShouldBe("1.0.0");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("")]
    public async Task GivenThePatchAtItsMaximum_WhenStoringWithAPrefix_ThenInvalidAndNothingIsAdded(string prefix)
    {
        await StoreAsync("q", "1.0.2147483647", null, Q);
        int addsBefore = _store.Adds.Count;

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", prefix, null, Q);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The query version cannot be incremented."]);
        _store.Adds.Count.ShouldBe(addsBefore);
    }

    [Fact]
    public async Task GivenAConcurrentStoreThatTakesTheComputedVersion_WhenStoring_ThenTheVersionIsRecomputedAndRetried()
    {
        _store.Rivals.Enqueue(Record("q", "1.0.0"));

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", null, null, Q);

        result.Value.Version.ShouldBe("1.0.1");
        _store.Adds.Select(add => add.Version.ToString()).ShouldBe(["1.0.0", "1.0.1"]);
    }

    [Fact]
    public async Task GivenTwoConcurrentStoresThatTakeTheComputedVersion_WhenStoring_ThenTheThirdAttemptSucceeds()
    {
        _store.Rivals.Enqueue(Record("q", "1.0.0"));
        _store.Rivals.Enqueue(Record("q", "1.0.1"));

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1", null, Q);

        result.Value.Version.ShouldBe("1.0.2");
        _store.Adds.Select(add => add.Version.ToString()).ShouldBe(["1.0.0", "1.0.1", "1.0.2"]);
    }

    [Fact]
    public async Task GivenThreeConcurrentStoresThatTakeTheComputedVersion_WhenStoring_ThenAlreadyExistsAfterThreeAttempts()
    {
        _store.Rivals.Enqueue(Record("q", "1.0.0"));
        _store.Rivals.Enqueue(Record("q", "1.0.1"));
        _store.Rivals.Enqueue(Record("q", "1.0.2"));

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", null, null, Q);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("A stored query with this name and version already exists."));
        _store.Adds.Count.ShouldBe(3);
    }

    [Fact]
    public async Task GivenAConcurrentStoreOfAnExactVersion_WhenStoring_ThenAlreadyExistsWithoutARetry()
    {
        _store.Rivals.Enqueue(Record("q", "1.0.0"));

        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1.0.0", null, Q);

        result.Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();
        _store.Adds.Count.ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public async Task GivenAnInvalidName_WhenStoring_ThenInvalidWithTheFixedSentenceAndNothingIsStoreAccessed(string name)
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync(name, "1.0.0", null, Q);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The qualified query name is not valid."]);
        AssertNoStoreAccess();
    }

    [Theory]
    [MemberData(nameof(InvalidVersions))]
    public async Task GivenAnInvalidVersion_WhenStoring_ThenInvalidWithTheFixedSentenceAndNothingIsStoreAccessed(string version)
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", version, null, Q);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors
            .ShouldBe(["The query version is not a valid SEMVER version or prefix."]);
        AssertNoStoreAccess();
    }

    [Theory]
    [InlineData("SQL")]
    [InlineData("AQL ")]
    [InlineData("")]
    [InlineData(Marker)]
    public async Task GivenAnotherQueryType_WhenStoring_ThenInvalidWithTheFixedSentence(string queryType)
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1.0.0", queryType, Q);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["Only the AQL query type is supported."]);
        AssertNoStoreAccess();
    }

    [Theory]
    [InlineData("SELECT zqmarker/uid/value FROM EHR e", "The AQL query is not valid (line 1, column 8).")]
    [InlineData("SELECT e/ehr_id/value FROM EHR e WHERE zqmarker", "The AQL query is not valid (line 1, column 48).")]
    public async Task GivenAnUnparseableQuery_WhenStoring_ThenInvalidWithTheLineAndColumnSentenceOnly(string q, string expected)
    {
        OpenEhrResult<StoredQueryView> result = await StoreAsync("q", "1.0.0", null, q);

        OpenEhrProblem.Invalid invalid = result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
        invalid.Errors.ShouldBe([expected]);
        invalid.Errors.ShouldAllBe(error => !error.Contains(Marker, StringComparison.OrdinalIgnoreCase));
        AssertNoStoreAccess();
    }

    [Theory]
    [InlineData("", "The AQL query is not valid (line 1, column 1).")]
    [InlineData(" ", "The AQL query is not valid (line 1, column 2).")]
    [InlineData("\r\n\t ", "The AQL query is not valid (line 2, column 3).")]
    public async Task GivenAnEmptyOrBlankQuery_WhenStoring_ThenInvalidWithExactlyWhatTheAdHocHandlerReports(string q, string expected)
    {
        var adHoc = new ExecuteAqlQueryHandler(
            Substitute.For<IAqlExecutor>(), new InMemoryOpenEhrStore(), _time, new AqlGuardrails(new OpenEhrApplicationOptions()));

        OpenEhrResult<StoredQueryView> stored = await StoreAsync("q", "1.0.0", null, q);
        OpenEhrResult<AqlResultSet> executed = await adHoc.HandleAsync(
            new ExecuteAqlQuery(Tenant, q, new Dictionary<string, object?>(), null, null, null), CancellationToken.None);

        stored.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([expected]);
        executed.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([expected]);
        AssertNoStoreAccess();
    }
    [Fact]
    public async Task GivenSeveralInvalidFields_WhenStoring_ThenTheNameIsReportedFirst()
    {
        OpenEhrResult<StoredQueryView> result = await _handler.HandleAsync(
            new StoreQueryCommand(Tenant, "aql", "x", "SQL", "not aql"), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The qualified query name is not valid."]);
    }

    [Theory]
    [InlineData("q", "1.0.0", "SELECT e/ehr_id/value FROM EHR e")]
    [InlineData("aql", "x", "not aql")]
    [InlineData("", "", "")]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenStoring_ThenNotSupportedBeforeAnythingIsValidatedReadOrWritten(
        string name, string version, string q)
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());
        templates.ShouldNotBeAssignableTo<IStoredQueryStore>();

        OpenEhrResult<StoredQueryView> result = await new StoreQueryHandler(templates, _time)
            .HandleAsync(new StoreQueryCommand(Tenant, name, version, "SQL", q), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupportedText));
        templates.Adds.ShouldBeEmpty();
        templates.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenATemplateStoreWithoutTheStoredQueryPort_WhenStoringWithNullFields_ThenNotSupportedInsteadOfAnException()
    {
        var templates = new CountingTemplateStore(new InMemoryOpenEhrStore());

        OpenEhrResult<StoredQueryView> result = await new StoreQueryHandler(templates, _time)
            .HandleAsync(new StoreQueryCommand(Tenant, null!, null, null, null!), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupportedText));
        templates.Adds.ShouldBeEmpty();
        templates.Reads.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenANullQueryText_WhenStoring_ThenItThrowsArgumentNullException()
    {
        await Should.ThrowAsync<ArgumentNullException>(
            () => _handler.HandleAsync(new StoreQueryCommand(Tenant, "q", null, null, null!), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(
            () => _handler.HandleAsync(new StoreQueryCommand(Tenant, null!, null, null, Q), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, CancellationToken.None));
    }

    private static StoredQueryRecord Record(string name, string version) =>
        new(QualifiedQueryName.Parse(name), QueryVersion.Parse(version), "AQL", "SELECT 9 FROM EHR e", DateTimeOffset.UnixEpoch);

    private Task<OpenEhrResult<StoredQueryView>> StoreAsync(string name, string? version, string? queryType, string q) =>
        _handler.HandleAsync(new StoreQueryCommand(Tenant, name, version, queryType, q), CancellationToken.None);

    private void AssertNoStoreAccess()
    {
        _store.Adds.ShouldBeEmpty();
        _store.Gets.ShouldBe(0);
        _store.Lists.ShouldBe(0);
    }
}
