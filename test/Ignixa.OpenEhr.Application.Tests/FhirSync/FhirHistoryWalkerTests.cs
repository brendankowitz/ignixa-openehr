// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

/// <summary>
/// <see cref="FhirHistoryWalker"/> over <see cref="FakeFhirSourceClient"/>: it follows <c>next</c> links under the base
/// to the end of the window, stops on anything else without completing, and returns the window's usable entries oldest
/// first.
/// </summary>
public sealed class FhirHistoryWalkerTests
{
    private const string Base = FhirSyncTestSettings.HttpsSource;
    private const string Page2 = Base + "/_history?ct=page-2";
    private const string Page3 = Base + "/_history?ct=page-3";
    private const string T1 = "2026-03-01T10:00:00.000+00:00";
    private const string T2 = "2026-03-01T11:00:00.000+00:00";
    private const string T3 = "2026-03-01T13:00:00.000+01:00";

    private static readonly FhirSyncWindow Window = new(FhirSyncTestSettings.InitialStart, new DateTimeOffset(2026, 12, 15, 4, 4, 36, TimeSpan.Zero));

    private readonly FakeFhirSourceClient _source = new();

    public static TheoryData<string> RefusedNextLinks => new()
    {
        "https://elsewhere.example.org/r4/_history?ct=page-2",
        "https://fhir.example.org/other/_history?ct=page-2",
        "https://fhir.example.org/r4x/_history?ct=page-2",
        "http://fhir.example.org/r4/_history?ct=page-2",
        "https://fhir.example.org:8443/r4/_history?ct=page-2",
        "https://fhir.example.org/r4/%2e%2e/admin",
        "_history?ct=page-2",
        "/r4/_history?ct=page-2",
        "",
        "https://fhir.example.org/r4/_history;jsessionid=x?ct=page-2",
        "https://fhir.example.org/r4;x=1/_history?ct=page-2",
        "https://fhir.example.org/r4/%2e/_history?ct=page-2",
        "https://fhir.example.org/r4/%2E%2E/r4/_history?ct=page-2",
        "https://fhir.example.org/r4%2f_history?ct=page-2",
        "https://fhir.example.org/r4%2F_history?ct=page-2",
        "https://fhir.example.org/r4%5c_history?ct=page-2",
        "https://fhir.example.org/r4%5C_history?ct=page-2",
        "https://fhir.example.org/r4/./_history?ct=page-2",
        "https://fhir.example.org/r4/x/../_history?ct=page-2",
        "https://fhir.example.org/r4\\_history?ct=page-2",
        "https://fhir.example.org\\r4/_history?ct=page-2",
        "https://fhir.example.org/r4//_history?ct=page-2",
        "https://fhir.example.org//r4/_history?ct=page-2",
        "https://user@fhir.example.org/r4/_history?ct=page-2",
        "https://user:pw@fhir.example.org/r4/_history?ct=page-2",
        "https://fhir.example.org/r4/Patient/_history?ct=page-2",
        "https://fhir.example.org/r4/Patient/p1/_history?ct=page-2",
        "https://fhir.example.org/r4/_history/x?ct=page-2",
        "https://fhir.example.org/r4/_history/?ct=page-2",
        "https://fhir.example.org/r4?ct=page-2",
        " https://fhir.example.org/r4/_history?ct=page-2",
    };

    public static TheoryData<string> AcceptedNextLinks => new()
    {
        "https://fhir.example.org/r4/_history?_getpages=abc&_pageoffset=100&_count=5",
        "https://fhir.example.org/r4/_history",
        "https://FHIR.Example.org:443/r4/_history?ct=page-2",
    };

    public static TheoryData<string> NotHistoryPages => new()
    {
        """{"resourceType":"Bundle","type":"searchset","entry":[]}""",
        """{"resourceType":"Parameters","type":"history"}""",
        """{"type":"history"}""",
        """{"resourceType":"Bundle"}""",
        """[{"resourceType":"Bundle","type":"history"}]""",
        """{"resourceType":"Bundle","type":"history","entry":{}}""",
        """{"resourceType":"Bundle","type":"history","link":{"relation":"next","url":"https://fhir.example.org/r4/_history"}}""",
    };

    public static TheoryData<string> FailedEntries => new()
    {
        """{"response":{"status":"500","outcome":{"resourceType":"OperationOutcome","issue":[{"severity":"fatal","code":"exception"}]}}}""",
        """{"response":{"status":"500 Internal Server Error"}}""",
        """{"request":{"method":"PUT","url":"Observation/x"},"response":{"status":"404 Not Found"}}""",
        """{"response":{"status":"OK"}}""",
        """{"response":{"status":"2000"}}""",
        """{"response":{"status":500}}""",
        """{"response":{"status":"200 OK","outcome":{"resourceType":"OperationOutcome","issue":[{"severity":"error","code":"processing"}]}}}""",
        """{"response":{"outcome":{"resourceType":"OperationOutcome","issue":[{"severity":"warning"},{"severity":"fatal"}]}}}""",
    };

    [Fact]
    public async Task GivenAnErrorFooterAfterAValidEntry_WhenWalked_ThenTheWalkStopsWithoutCompleting()
    {
        JsonNode footer = JsonNode.Parse(
            """{"response":{"status":"500","outcome":{"resourceType":"OperationOutcome","issue":[{"severity":"fatal","code":"exception"}]}}}""")!;
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, Upsert("Observation", "a", "1", T1), footer));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("A history entry reports that the FHIR source failed, so the window cannot be read completely.", 1));
    }

    [Theory]
    [MemberData(nameof(FailedEntries))]
    public async Task GivenAnEntryWhoseResponseIsNotASuccess_WhenWalked_ThenTheWalkStops(string entry)
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, Upsert("Observation", "a", "1", T1), JsonNode.Parse(entry)!));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped(FhirHistoryWalker.EntryFailed, 1));
    }

    [Theory]
    [InlineData("201")]
    [InlineData("200 OK")]
    [InlineData("204 No Content")]
    public async Task GivenAnEntryWithASuccessStatusAndOnlyWarnings_WhenWalked_ThenItIsKept(string status)
    {
        JsonObject entry = Upsert("Observation", "a", "1", T1);
        entry["response"] = new JsonObject
        {
            ["status"] = status,
            ["outcome"] = JsonNode.Parse("""{"resourceType":"OperationOutcome","issue":[{"severity":"warning"},{"severity":"information"}]}"""),
        };
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, entry));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.ShouldHaveSingleItem().LogicalId.ShouldBe("a");
    }

    [Fact]
    public async Task GivenEntriesOnAndAroundTheWindowsBounds_WhenWalked_ThenOnlyThoseFromItsStartToBeforeItsEndAreReturned()
    {
        var window = new FhirSyncWindow(new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 3, 1, 11, 0, 0, TimeSpan.Zero));
        _source.Serve(
            window.FirstPageUri(Tenant()).AbsoluteUri,
            Page(
                null,
                Upsert("Observation", "before-start", "1", "2026-03-01T09:59:59.999Z"),
                Upsert("Observation", "on-start", "1", "2026-03-01T10:00:00.000+00:00"),
                Upsert("Observation", "before-end", "1", "2026-03-01T10:59:59.999Z"),
                Upsert("Observation", "on-end", "1", "2026-03-01T12:00:00.000+01:00"),
                Delete("Observation/deleted-on-end", "W/\"2\"", "2026-03-01T11:00:00Z")));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), window, CancellationToken.None);

        FhirHistoryWalk.Completed completed = walk.ShouldBeOfType<FhirHistoryWalk.Completed>();
        completed.Entries.Select(e => e.LogicalId).ShouldBe(["on-start", "before-end"]);
        completed.Skipped.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAWindowOfTwoPages_WhenWalked_ThenEveryEntryOfBothIsReturned()
    {
        Uri first = Window.FirstPageUri(Tenant());
        _source
            .Serve(first.AbsoluteUri, Page(Page2, Upsert("Observation", "b", "1", T2)))
            .Serve(Page2, Page(null, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        FhirHistoryWalk.Completed completed = walk.ShouldBeOfType<FhirHistoryWalk.Completed>();
        completed.PagesRead.ShouldBe(2);
        completed.Entries.Select(e => e.LogicalId).ShouldBe(["a", "b"]);
        completed.Skipped.ShouldBeEmpty();
        _source.Requested.ShouldBe([first.AbsoluteUri, Page2]);
    }

    [Fact]
    public async Task GivenEntriesNewestFirstAcrossPages_WhenWalked_ThenTheyAreOrderedByLastUpdatedThenNumericVersion()
    {
        Uri first = Window.FirstPageUri(Tenant());
        _source
            .Serve(first.AbsoluteUri, Page(Page2, Upsert("Observation", "a", "10", T3), Upsert("Observation", "a", "9", T3), Upsert("Patient", "p", "2", T2)))
            .Serve(Page2, Page(null, Upsert("Observation", "c", "b", T1), Upsert("Observation", "c", "a", T1), Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => $"{e.ResourceType}/{e.LogicalId}/{e.VersionId}")
            .ShouldBe(["Observation/a/1", "Observation/c/a", "Observation/c/b", "Patient/p/2", "Observation/a/9", "Observation/a/10"]);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("POST")]
    [InlineData("PATCH")]
    public async Task GivenAnUpsert_WhenWalked_ThenItsIdentityAndItsResourceAsPagedAreReturned(string method)
    {
        JsonObject entry = Upsert("Observation", "obs-1.x", "3", T3, method);
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, entry));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        FhirHistoryEntry read = walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.ShouldHaveSingleItem();
        read.Operation.ShouldBe(FhirHistoryOperation.Upsert);
        read.ResourceType.ShouldBe("Observation");
        read.LogicalId.ShouldBe("obs-1.x");
        read.VersionId.ShouldBe("3");
        read.LastUpdated.ShouldBe(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        Encoding.UTF8.GetString(read.Resource.Span).ShouldBe(entry["resource"]!.ToJsonString());
    }

    [Fact]
    public async Task GivenAnUpsertWithoutMetaVersionButWithAnEtag_WhenWalked_ThenTheEtagVersionIsUsed()
    {
        JsonObject entry = Upsert("Observation", "a", version: null, lastUpdated: null);
        entry["response"] = new JsonObject { ["status"] = "200 OK", ["etag"] = "W/\"7\"", ["lastModified"] = T2 };
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, entry));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        FhirHistoryEntry read = walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.ShouldHaveSingleItem();
        read.VersionId.ShouldBe("7");
        read.LastUpdated.ShouldBe(new DateTimeOffset(2026, 3, 1, 11, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task GivenADelete_WhenWalked_ThenItsIdentityComesFromTheRequestUrlAndTheResponse()
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, Delete("Observation/a", "W/\"4\"", T2)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        FhirHistoryEntry read = walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.ShouldHaveSingleItem();
        read.Operation.ShouldBe(FhirHistoryOperation.Delete);
        (read.ResourceType, read.LogicalId, read.VersionId).ShouldBe(("Observation", "a", "4"));
        read.LastUpdated.ShouldBe(new DateTimeOffset(2026, 3, 1, 11, 0, 0, TimeSpan.Zero));
        read.Resource.IsEmpty.ShouldBeTrue();
    }

    [Theory]
    [InlineData("no-version", FhirHistoryWalker.SkipNoVersion)]
    [InlineData("bad-version", FhirHistoryWalker.SkipNoVersion)]
    [InlineData("no-id", FhirHistoryWalker.SkipNoIdentity)]
    [InlineData("bad-id", FhirHistoryWalker.SkipNoIdentity)]
    [InlineData("bad-type", FhirHistoryWalker.SkipNoIdentity)]
    [InlineData("no-last-updated", FhirHistoryWalker.SkipNoLastUpdated)]
    [InlineData("bad-last-updated", FhirHistoryWalker.SkipNoLastUpdated)]
    [InlineData("get", FhirHistoryWalker.SkipMethod)]
    [InlineData("no-request", FhirHistoryWalker.SkipMethod)]
    [InlineData("not-an-object", FhirHistoryWalker.SkipMethod)]
    [InlineData("no-resource", FhirHistoryWalker.SkipNoResource)]
    [InlineData("delete-no-etag", FhirHistoryWalker.SkipNoVersion)]
    [InlineData("delete-no-url", FhirHistoryWalker.SkipNoIdentity)]
    [InlineData("delete-bad-url", FhirHistoryWalker.SkipNoIdentity)]
    [InlineData("delete-no-last-modified", FhirHistoryWalker.SkipNoLastUpdated)]
    public async Task GivenAnUnusableEntry_WhenWalked_ThenItIsSkippedWithItsFixedReasonAndTheOthersKept(string malformation, string reason)
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, Upsert("Observation", "kept", "1", T1), Malformed(malformation)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        FhirHistoryWalk.Completed completed = walk.ShouldBeOfType<FhirHistoryWalk.Completed>();
        completed.Entries.ShouldHaveSingleItem().LogicalId.ShouldBe("kept");
        completed.Skipped.ShouldBe([reason]);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("type")]
    [InlineData("method")]
    [InlineData("status")]
    [InlineData("next")]
    [InlineData("bundle-type")]
    public async Task GivenAStringThatCannotBeDecoded_WhenWalked_ThenItIsTreatedAsInvalidWithTheFixedOutcome(string member)
    {
        const string Lone = "LONE-SURROGATE";
        JsonObject entry = Upsert("Observation", "a", "1", T1);
        string? next = null;
        switch (member)
        {
            case "version": entry["resource"]!["meta"]!["versionId"] = Lone; break;
            case "type": entry["resource"]!["resourceType"] = Lone; break;
            case "method": entry["request"]!["method"] = Lone; break;
            case "status": entry["response"]!["status"] = Lone; break;
            case "next": next = Lone; break;
            case "bundle-type": break;
            default: throw new ArgumentOutOfRangeException(nameof(member), member, "Unknown member.");
        }

        string page = Page(next, entry);
        page = member == "bundle-type" ? page.Replace("\"history\"", $"\"{Lone}\"", StringComparison.Ordinal) : page;
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, page.Replace(Lone, "\\ud800", StringComparison.Ordinal));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        object outcome = walk switch
        {
            FhirHistoryWalk.Completed completed => completed.Skipped.ShouldHaveSingleItem(),
            FhirHistoryWalk.Stopped stopped => stopped.Reason,
            _ => walk,
        };
        outcome.ShouldBe(member switch
        {
            "version" => FhirHistoryWalker.SkipNoVersion,
            "type" => FhirHistoryWalker.SkipNoIdentity,
            "method" => FhirHistoryWalker.SkipMethod,
            "status" => FhirHistoryWalker.EntryFailed,
            "next" => FhirHistoryWalker.UndecodableLink,
            _ => FhirHistoryWalker.NotHistory,
        });
    }

    [Theory]
    [InlineData("\"relation\":\"next\"", "\"relation\":\"\\ud800\"")]
    [InlineData("\"url\":\"" + Base + "/_history\"", "\"url\":\"\\ud800\"")]
    public async Task GivenALinkWhoseRelationOrUrlCannotBeDecoded_WhenWalked_ThenTheWalkStopsInsteadOfReadingItAsNotNext(string member, string undecodable)
    {
        // The undecodable relation is on the only link that carries the continuation: read as "not next", the walk would
        // report the window complete with page 2 unread. An undecodable url on any link (here self) stops it as well.
        string page = Page(Page2, Upsert("Observation", "a", "1", T1));
        page.ShouldContain(member);
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, page.Replace(member, undecodable, StringComparison.Ordinal))
            .Serve(Page2, Page(null, Upsert("Observation", "b", "1", T2)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("A history page has a link whose relation or url is not a valid string.", 1));
        _source.Requested.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("\"https://elsewhere.example.org/r4/Observation/a\"")]
    [InlineData("\"https://fhir.example.org/r4/Observation/b\"")]
    [InlineData("\"https://fhir.example.org/r4/Observation/a/_history/2\"")]
    [InlineData("\"https://fhir.example.org/r4/Observation/a/\"")]
    [InlineData("\"Observation/b\"")]
    [InlineData("\"Patient/a\"")]
    [InlineData("\"Observation/a/_history/2\"")]
    [InlineData("\"Observation/a/\"")]
    [InlineData("\"/Observation/a\"")]
    [InlineData("\"observation/a\"")]
    [InlineData("\"r4/Observation/a\"")]
    [InlineData("\"Observation/a/_history\"")]
    [InlineData("\"urn:uuid:00000000-0000-0000-0000-0000000000e0\"")]
    [InlineData("\"\"")]
    [InlineData("\"\\ud800\"")]
    [InlineData("42")]
    [InlineData("null")]
    public async Task GivenAnEntryWhoseFullUrlIsNotTheSourcesUrlOfItsResource_WhenWalked_ThenItIsReturnedMarkedForeignAndTheWalkGoesOn(string fullUrl)
    {
        JsonObject foreign = Upsert("Observation", "a", "1", T1);
        foreign["fullUrl"] = "FULL-URL";
        string page = Page(null, foreign, Upsert("Observation", "c", "1", T2)).Replace("\"FULL-URL\"", fullUrl, StringComparison.Ordinal);
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, page);

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => (e.LogicalId, e.HasForeignFullUrl)).ShouldBe([("a", true), ("c", false)]);
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4/Observation/a")]
    [InlineData("https://fhir.example.org/r4/Observation/a/_history/1")]
    [InlineData("Observation/a")]
    [InlineData("Observation/a/_history/1")]
    [InlineData(null)]
    public async Task GivenAnEntryWhoseFullUrlIsTheSourcesUrlOfItsResourceOrVersionOrAbsent_WhenWalked_ThenItIsNotMarkedForeign(string? fullUrl)
    {
        JsonObject upsert = Upsert("Observation", "a", "1", T1);
        JsonObject delete = Delete("Observation/a", "W/\"1\"", T1);
        upsert.Remove("fullUrl");
        if (fullUrl is not null)
        {
            upsert["fullUrl"] = fullUrl;
            delete["fullUrl"] = fullUrl;
        }

        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, upsert, delete));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => e.HasForeignFullUrl).ShouldBe([false, false]);
    }

    [Fact]
    public async Task GivenIgnixaFhirsHistoryEntriesWithTheirRelativeFullUrl_WhenWalked_ThenTheyAreReadAndNotMarkedForeign()
    {
        // The shape Ignixa FHIR writes (StreamingBundleSerializer): a version-agnostic relative fullUrl, the request, and
        // a response with status, lastModified in the round-trip format and a weak etag.
        JsonNode upsert = JsonNode.Parse(
            """
            {"fullUrl":"Observation/a",
             "resource":{"resourceType":"Observation","id":"a","meta":{"versionId":"1","lastUpdated":"2026-03-01T10:00:00.000+00:00"},"status":"final"},
             "request":{"method":"PUT","url":"Observation/a"},
             "response":{"status":"200","lastModified":"2026-03-01T10:00:00.0000000+00:00","etag":"W/\"1\""}}
            """)!;
        JsonNode delete = JsonNode.Parse(
            """
            {"fullUrl":"Observation/a",
             "request":{"method":"DELETE","url":"Observation/a"},
             "response":{"status":"204","lastModified":"2026-03-01T11:00:00.0000000+00:00","etag":"W/\"2\""}}
            """)!;
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, delete, upsert));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries
            .Select(e => (e.Operation, e.ResourceType, e.LogicalId, e.VersionId, e.HasForeignFullUrl))
            .ShouldBe([
                (FhirHistoryOperation.Upsert, "Observation", "a", "1", false),
                (FhirHistoryOperation.Delete, "Observation", "a", "2", false)]);
    }

    [Fact]
    public async Task GivenADeletionWhoseFullUrlIsAnotherServers_WhenWalked_ThenItIsReturnedMarkedForeign()
    {
        JsonObject delete = Delete("Observation/a", "W/\"2\"", T1);
        delete["fullUrl"] = "https://elsewhere.example.org/r4/Observation/a";
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null, delete));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.ShouldHaveSingleItem().HasForeignFullUrl.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, -1)]
    [InlineData(-3600, 3600)]
    public async Task GivenANextLinkThatRewritesTheWindowsSinceOrUntil_WhenWalked_ThenTheWalkStopsWithoutFollowingIt(int sinceShift, int untilShift)
    {
        string next = NextLink(Window.Start.AddSeconds(sinceShift).ToString("o", CultureInfo.InvariantCulture), Window.End.AddSeconds(untilShift).ToString("o", CultureInfo.InvariantCulture));
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's next link changes the window's _since or _until.", 1));
        _source.Requested.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00Z", "not-an-instant")]
    [InlineData("", "2026-12-15T04:04:36Z")]
    public async Task GivenANextLinkWhoseSinceOrUntilIsNotAnInstant_WhenWalked_ThenTheWalkStopsWithoutFollowingIt(string since, string until)
    {
        string next = NextLink(since, until);
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's next link changes the window's _since or _until.", 1));
    }

    [Fact]
    public async Task GivenANextLinkWithASecondSinceThatDiffers_WhenWalked_ThenTheWalkStopsWithoutFollowingIt()
    {
        string next = NextLink("2026-01-01T00:00:00Z", "2026-12-15T04:04:36Z") + "&_since=2025-12-01T00%3A00%3A00Z";
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's next link changes the window's _since or _until.", 1));
    }

    [Theory]
    [InlineData("_SINCE", "2025-12-01T00%3A00%3A00Z")]
    [InlineData("_Until", "2026-12-15T05%3A00%3A00Z")]
    [InlineData("%5FsInCe", "2025-12-01T00%3A00%3A00Z")]
    public async Task GivenANextLinkThatChangesABoundUnderAnotherCaseOfItsName_WhenWalked_ThenTheWalkStopsWithoutFollowingIt(string name, string value)
    {
        // The source reads query names case-insensitively (ASP.NET Core), so _SINCE is the window's _since.
        string next = NextLink("2026-01-01T00:00:00Z", "2026-12-15T04:04:36Z") + $"&{name}={value}";
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's next link changes the window's _since or _until.", 1));
        _source.Requested.Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenANextLinkThatKeepsTheWindowsBoundsUnderAnotherCaseOfTheirNames_WhenWalked_ThenItIsFollowed()
    {
        string next = $"{Base}/_history?_SINCE=2026-01-01T00%3A00%3A00Z&_Until=2026-12-15T04%3A04%3A36Z&_count=100&ct=page-2";
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)))
            .Serve(next, Page(null, Upsert("Observation", "b", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => e.LogicalId).ShouldBe(["a", "b"]);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00.0000000+00:00", "2026-12-15T04:04:36.0000000+00:00")]
    [InlineData("2026-01-01T00:00:00Z", "2026-12-15T04:04:36Z")]
    [InlineData("2026-01-01T01:00:00+01:00", "2026-12-15T04:04:36.000Z")]
    public async Task GivenANextLinkThatKeepsTheWindowsSinceAndUntilAsTheSameInstants_WhenWalked_ThenItIsFollowed(string since, string until)
    {
        string next = NextLink(since, until);
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)))
            .Serve(next, Page(null, Upsert("Observation", "b", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => e.LogicalId).ShouldBe(["a", "b"]);
    }

    [Theory]
    [MemberData(nameof(RefusedNextLinks))]
    public async Task GivenANextLinkNotUnderTheBase_WhenWalked_ThenTheWalkStopsWithoutFollowingIt(string next)
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped(
            "The FHIR source's next link is not an absolute URL under its configured base URL.", 1));
        _source.Requested.Count.ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(AcceptedNextLinks))]
    public async Task GivenANextLinkToTheSystemHistoryWithAnotherQuery_WhenWalked_ThenItIsFollowed(string next)
    {
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(next, Upsert("Observation", "a", "1", T1)))
            .Serve(next, Page(null, Upsert("Observation", "b", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Select(e => e.LogicalId).ShouldBe(["a", "b"]);
        _source.Requested[1].ShouldBe(new Uri(next).AbsoluteUri);
    }

    [Theory]
    [MemberData(nameof(NotHistoryPages))]
    public async Task GivenAPageThatIsNotAHistoryBundle_WhenWalked_ThenTheWalkStops(string page)
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, page);

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's history page is not a history Bundle.", 1));
    }

    [Fact]
    public async Task GivenAPageThatIsNotJson_WhenWalked_ThenTheWalkStops()
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, "<Bundle/>");

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source's history page is not JSON within the sync job's bounds.", 1));
    }

    [Fact]
    public async Task GivenAPageDeeperThan64_WhenWalked_ThenTheWalkStops()
    {
        string deep = new string('[', 70) + new string(']', 70);
        _source.Serve(
            Window.FirstPageUri(Tenant()).AbsoluteUri,
            """{"resourceType":"Bundle","type":"history","entry":[{"resource":{"resourceType":"Observation","deep":""" + deep + "}}]}");

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped(FhirHistoryWalker.NotJson, 1));
    }

    [Fact]
    public async Task GivenMorePagesThanARunReads_WhenWalked_ThenTheWalkStopsAfterTheLastAllowedPage()
    {
        _source
            .Serve(Window.FirstPageUri(Tenant(maxPages: 2)).AbsoluteUri, Page(Page2, Upsert("Observation", "a", "1", T1)))
            .Serve(Page2, Page(Page3, Upsert("Observation", "b", "1", T1)))
            .Serve(Page3, Page(null, Upsert("Observation", "c", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(maxPages: 2), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The history window has more pages than one run reads (MaxPagesPerRun).", 2));
        _source.Requested.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenExactlyAsManyPagesAsARunReads_WhenWalked_ThenTheWalkCompletes()
    {
        _source
            .Serve(Window.FirstPageUri(Tenant(maxPages: 2)).AbsoluteUri, Page(Page2, Upsert("Observation", "a", "1", T1)))
            .Serve(Page2, Page(null, Upsert("Observation", "b", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(maxPages: 2), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().PagesRead.ShouldBe(2);
    }

    [Fact]
    public async Task GivenPagesThatAddUpToMoreBytesThanARunHolds_WhenWalked_ThenTheWalkStopsAtThePageThatExceedsTheBound()
    {
        string first = Page(Page2, Upsert("Observation", "a", "1", T1));
        string second = Page(Page3, Upsert("Observation", "b", "1", T1));
        long bound = Encoding.UTF8.GetByteCount(first) + Encoding.UTF8.GetByteCount(second) - 1;
        _source
            .Serve(Window.FirstPageUri(Tenant(maxWindowBytes: bound)).AbsoluteUri, first)
            .Serve(Page2, second)
            .Serve(Page3, Page(null, Upsert("Observation", "c", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(maxWindowBytes: bound), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The history window is larger than one run holds (MaxWindowBytes).", 2));
        _source.Requested.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenPagesThatAddUpToExactlyTheBytesARunHolds_WhenWalked_ThenTheWalkCompletes()
    {
        string first = Page(Page2, Upsert("Observation", "a", "1", T1));
        string second = Page(null, Upsert("Observation", "b", "1", T1));
        long bound = Encoding.UTF8.GetByteCount(first) + Encoding.UTF8.GetByteCount(second);
        _source
            .Serve(Window.FirstPageUri(Tenant(maxWindowBytes: bound)).AbsoluteUri, first)
            .Serve(Page2, second);

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(maxWindowBytes: bound), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GivenAPageWithMoreEntriesThanThePageSize_WhenWalked_ThenTheWalkStops()
    {
        _source.Serve(
            Window.FirstPageUri(Tenant(pageSize: 1)).AbsoluteUri,
            Page(null, Upsert("Observation", "a", "1", T1), Upsert("Observation", "b", "1", T2)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(pageSize: 1), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("A history page has more entries than the sync job asks for (PageSize).", 1));
    }

    [Fact]
    public async Task GivenAContinuationPageWithMoreEntriesThanThePageSize_WhenWalked_ThenTheWalkStopsWhateverItsCountAsks()
    {
        const string Continuation = Base + "/_history?ct=page-2&_count=1000";
        _source
            .Serve(Window.FirstPageUri(Tenant(pageSize: 1)).AbsoluteUri, Page(Continuation, Upsert("Observation", "a", "1", T1)))
            .Serve(Continuation, Page(null, Upsert("Observation", "b", "1", T1), Upsert("Observation", "c", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(pageSize: 1), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped(FhirHistoryWalker.TooManyEntries, 2));
    }

    [Fact]
    public async Task GivenPagesOfExactlyThePageSize_WhenWalked_ThenTheWalkCompletes()
    {
        _source
            .Serve(Window.FirstPageUri(Tenant(pageSize: 2)).AbsoluteUri, Page(Page2, Upsert("Observation", "a", "1", T1), Upsert("Observation", "b", "1", T1)))
            .Serve(Page2, Page(null, Upsert("Observation", "c", "1", T1), Upsert("Observation", "d", "1", T1)));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(pageSize: 2), Window, CancellationToken.None);

        walk.ShouldBeOfType<FhirHistoryWalk.Completed>().Entries.Count.ShouldBe(4);
    }

    [Fact]
    public async Task GivenAFailedSecondPage_WhenWalked_ThenTheWalkStopsWithTheClientsReason()
    {
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(Page2, Upsert("Observation", "a", "1", T1)))
            .Serve(new Uri(Page2), new FhirSourceRead.Failed(HttpFhirSourceClient.TimedOut));

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped(HttpFhirSourceClient.TimedOut, 2));
    }

    [Fact]
    public async Task GivenASecondPageLargerThanOneResponse_WhenWalked_ThenTheWalkStopsWithItsOwnTooLargeReason()
    {
        _source
            .Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(Page2, Upsert("Observation", "a", "1", T1)))
            .Serve(new Uri(Page2), new FhirSourceRead.TooLarge());

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("A history page is larger than one response holds (MaxResponseBytes).", 2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenNoHistoryEndpoint_WhenWalked_ThenTheWalkStops(bool gone)
    {
        _source.Serve(Window.FirstPageUri(Tenant()), gone ? new FhirSourceRead.Gone() : new FhirSourceRead.NotFound());

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), Window, CancellationToken.None);

        walk.ShouldBe(new FhirHistoryWalk.Stopped("The FHIR source has no system history at its base URL.", 1));
    }

    [Fact]
    public async Task GivenAnEmptyWindow_WhenWalked_ThenNothingIsRequested()
    {
        var empty = new FhirSyncWindow(Window.End, Window.End);

        FhirHistoryWalk walk = await Walker().WalkAsync(Tenant(), empty, CancellationToken.None);

        FhirHistoryWalk.Completed completed = walk.ShouldBeOfType<FhirHistoryWalk.Completed>();
        completed.Entries.ShouldBeEmpty();
        completed.PagesRead.ShouldBe(0);
        _source.Requested.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACanceledToken_WhenWalked_ThenTheCancellationIsThrown()
    {
        _source.Serve(Window.FirstPageUri(Tenant()).AbsoluteUri, Page(null));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Walker().WalkAsync(Tenant(), Window, canceled.Token));
    }

    private static FhirSyncTenant Tenant(
        int maxPages = FhirSyncTenantOptions.DefaultMaxPagesPerRun,
        long maxWindowBytes = FhirSyncTenantOptions.DefaultMaxWindowBytes,
        int pageSize = FhirSyncTenantOptions.DefaultPageSize)
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ValidTenant();
        options.MaxPagesPerRun = maxPages;
        options.MaxWindowBytes = maxWindowBytes;
        options.PageSize = pageSize;
        return FhirSyncTestSettings.Settings(null, options).Tenants.ShouldHaveSingleItem();
    }

    // A next link to the system history with the given _since and _until (percent-encoded) and a continuation token.
    private static string NextLink(string since, string until) =>
        $"{Base}/_history?_since={Uri.EscapeDataString(since)}&_until={Uri.EscapeDataString(until)}&_count=100&ct=page-2";

    private static JsonObject Upsert(string type, string id, string? version, string? lastUpdated, string method = "PUT")
    {
        var meta = new JsonObject();
        if (version is not null)
        {
            meta["versionId"] = version;
        }

        if (lastUpdated is not null)
        {
            meta["lastUpdated"] = lastUpdated;
        }

        return new JsonObject
        {
            ["fullUrl"] = $"{Base}/{type}/{id}",
            ["resource"] = new JsonObject { ["resourceType"] = type, ["id"] = id, ["meta"] = meta, ["status"] = "final" },
            ["request"] = new JsonObject { ["method"] = method, ["url"] = $"{type}/{id}" },
            ["response"] = new JsonObject { ["status"] = "200 OK" },
        };
    }

    private static JsonObject Delete(string? url, string? etag, string? lastModified)
    {
        var request = new JsonObject { ["method"] = "DELETE" };
        if (url is not null)
        {
            request["url"] = url;
        }

        var response = new JsonObject { ["status"] = "204 No Content" };
        if (etag is not null)
        {
            response["etag"] = etag;
        }

        if (lastModified is not null)
        {
            response["lastModified"] = lastModified;
        }

        return new JsonObject { ["request"] = request, ["response"] = response };
    }

    private static JsonNode Malformed(string malformation)
    {
        JsonObject entry = Upsert("Observation", "x", "1", T1);
        JsonObject resource = entry["resource"]!.AsObject();
        JsonObject meta = resource["meta"]!.AsObject();
        switch (malformation)
        {
            case "no-version": meta.Remove("versionId"); break;
            case "bad-version": meta["versionId"] = "1 2"; break;
            case "no-id": resource.Remove("id"); break;
            case "bad-id": resource["id"] = "a/b"; break;
            case "bad-type": resource["resourceType"] = "observation"; break;
            case "no-last-updated": meta.Remove("lastUpdated"); break;
            case "bad-last-updated": meta["lastUpdated"] = "yesterday"; break;
            case "get": entry["request"]!["method"] = "GET"; break;
            case "no-request": entry.Remove("request"); break;
            case "not-an-object": return JsonValue.Create("entry")!;
            case "no-resource": entry.Remove("resource"); break;
            case "delete-no-etag": return Delete("Observation/x", null, T1);
            case "delete-no-url": return Delete(null, "W/\"1\"", T1);
            case "delete-bad-url": return Delete("Observation/x/y", "W/\"1\"", T1);
            case "delete-no-last-modified": return Delete("Observation/x", "W/\"1\"", null);
            default: throw new ArgumentOutOfRangeException(nameof(malformation), malformation, "Unknown malformation.");
        }

        return entry;
    }

    private static string Page(string? next, params JsonNode[] entries)
    {
        var links = new JsonArray { new JsonObject { ["relation"] = "self", ["url"] = Base + "/_history" } };
        if (next is not null)
        {
            links.Add(new JsonObject { ["relation"] = "next", ["url"] = next });
        }

        var entryArray = new JsonArray();
        foreach (JsonNode entry in entries)
        {
            entryArray.Add(entry);
        }

        return new JsonObject
        {
            ["resourceType"] = "Bundle",
            ["type"] = "history",
            ["link"] = links,
            ["entry"] = entryArray,
        }.ToJsonString();
    }

    private FhirHistoryWalker Walker() => new(_source);
}
