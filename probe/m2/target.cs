// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

// Observes how FHIR servers treat the writes that the FHIR bridge (ADR 2613, M2) depends on, side by side.
//   dotnet run probe/m2/target.cs -- "<name>=<FHIR base URL>" ["<name>=<FHIR base URL>" ...]
// It writes synthetic resources with new random ids. It prints one Markdown row per check and one column per server.
// It records what a server does and does not judge it. Exit code 1: at least one check could not be observed, because a
// request failed, a server answered 5xx, or a write that only prepares the check was refused.
// Exception: in the row "20 races", a 5xx to one of the two racing requests is counted in the table and does not fail the
// job, so a green job does not mean "no 5xx". A connection failure or a timeout fails that row as well.

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length == 0)
{
    await Console.Error.WriteLineAsync("usage: target.cs \"<name>=<FHIR base URL>\" ...");
    return 2;
}

const string Own = "https://openehr.example.org/tenant/1";
const string Foreign = "https://foreign.example.org";

(string Name, Func<Server, Task<string>> Observe)[] checks =
[
    ("Server", async s =>
    {
        JsonNode capability = (await s.Get("metadata")).Json ?? throw new InvalidOperationException("no CapabilityStatement");
        JsonNode? basic = capability["rest"]?[0]?["resource"]?.AsArray().FirstOrDefault(r => (string?)r?["type"] == "Basic");
        if (basic is null || capability["software"]?["name"] is null || capability["fhirVersion"] is null)
        {
            throw new InvalidOperationException("the CapabilityStatement does not name the software, the FHIR version or Basic");
        }

        return $"{capability["software"]!["name"]} {Stated(capability["software"]!["version"])}, FHIR {capability["fhirVersion"]}; Basic: "
            + $"versioning={Stated(basic["versioning"])}, readHistory={Stated(basic["readHistory"])}, updateCreate={Stated(basic["updateCreate"])}";
    }),
    ("Create with PUT: 63-character id with a dot", async s =>
    {
        string id = NewId();
        Answer put = await s.Put(Basic(id, "one", "a1"));
        Answer get = await s.Get("Basic/" + id);
        return $"PUT {put.Status}, ETag {put.ETag ?? "none"}, GET {get.Status}, id kept: {YesNo((string?)get.Json?["id"] == id)}";
    }),

    // Where the attempt id and the source survive.
    ("Attempt ID after one write, by place", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        return Markers((await s.MustGet("Basic/" + id)).Json);
    }),
    ("Attempt ID per version: own a1, own a2, then a foreign write without one", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        await s.MustPut(Basic(id, "two", "a2"));
        await s.MustPut(Basic(id, "foreign", null));
        return string.Join("; ", (await s.History($"Basic/{id}/_history")).Select(e => $"v{Version(e["resource"])}: {Markers(e["resource"])}"));
    }),
    ("meta.source per version: own, then foreign, then none", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        await s.MustPut(Basic(id, "foreign", null));
        JsonObject none = Basic(id, "none", null);
        none.Remove("meta");
        await s.MustPut(none);
        return string.Join("; ", (await s.History($"Basic/{id}/_history")).Select(e => $"v{Version(e["resource"])}: {Source(e["resource"])}"));
    }),
    ("Tag accumulation: tag a1, then a2, then a write without a tag", async s =>
    {
        string id = NewId();
        List<string> seen = [];
        foreach (string? attempt in new[] { "a1", "a2", null })
        {
            await s.MustPut(Basic(id, "tag " + attempt, attempt));
            seen.Add($"[{Tags((await s.MustGet("Basic/" + id)).Json)}]");
        }

        return string.Join(" -> ", seen);
    }),
    ("Only the attempt ID changes", async s =>
    {
        List<string> seen = [];
        foreach (string place in new[] { "extension", "tag" })
        {
            string id = NewId();
            Answer first = await s.MustPut(OnlyIn(place, Basic(id, "one", "a1")));
            Answer second = await s.MustPut(OnlyIn(place, Basic(id, "one", "a2")));
            seen.Add($"meta.{place}: v{Version(first.Json)} -> v{Version(second.Json)}, now {Markers((await s.MustGet("Basic/" + id)).Json)}");
        }

        return string.Join("; ", seen);
    }),
    ("Identical body sent twice", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        Answer second = await s.MustPut(Basic(id, "one", "a1"));
        return $"v{Version(first.Json)} -> v{Version(second.Json)}";
    }),

    // Preconditions.
    ("Version conflict: PUT with the current, then a stale If-Match", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        Answer current = await s.MustReplace(first, Basic(id, "two", "a2"), ifMatch: first.IfMatch);
        Answer stale = await s.Put(Basic(id, "late", "a3"), ifMatch: first.IfMatch);
        return $"current {current.Status}, stale {stale.Status}; {await s.State(id)}";
    }),
    ("Create precondition: PUT with If-None-Match: *", async s =>
    {
        string id = NewId();
        Answer absent = await s.Put(Basic(id, "one", "a1"), ifNoneMatch: "*");
        string existingId = NewId();
        await s.MustPut(Basic(existingId, "one", "a1"));
        Answer existing = await s.Put(Basic(existingId, "two", "a2"), ifNoneMatch: "*");
        return $"absent {absent.Status}, {await s.State(id)}; existing {existing.Status}, {await s.State(existingId)}";
    }),
    ("PUT with If-Match on an id that never existed", async s =>
    {
        string id = NewId();
        Answer put = await s.Put(Basic(id, "one", "a1"), ifMatch: "W/\"1\"");
        return $"PUT {put.Status}; {await s.State(id)}";
    }),
    ("DELETE with a stale If-Match", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        await s.MustReplace(first, Basic(id, "two", "a2"));
        Answer delete = await s.Delete("Basic/" + id, first.IfMatch);
        return $"DELETE {delete.Status}; {await s.State(id)}; history: {Entries(await s.History($"Basic/{id}/_history"))}";
    }),
    ("DELETE with the current If-Match", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        Answer delete = await s.Delete("Basic/" + id, first.IfMatch);
        return $"DELETE {delete.Status}; {await s.State(id)}";
    }),
    ("PUT with the If-Match from before a delete", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        await s.MustDelete(id);
        Answer put = await s.Put(Basic(id, "late", "a2"), ifMatch: first.IfMatch);
        return $"PUT {put.Status}; {await s.State(id)}";
    }),
    ("20 parallel PUTs with the same If-Match", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a0"));
        Answer[] answers = await Task.WhenAll(Enumerable.Range(1, 20).Select(i => s.Put(Basic(id, "p" + i, "p" + i), ifMatch: first.IfMatch)));
        return $"{Statuses(answers)}; versions {(await s.History($"Basic/{id}/_history")).Count}";
    }),
    ("20 parallel creates of one id, no precondition", async s =>
    {
        string id = NewId();
        Answer[] answers = await Task.WhenAll(Enumerable.Range(1, 20).Select(i => s.Put(Basic(id, "p" + i, "p" + i))));
        return $"{Statuses(answers)}; versions {(await s.History($"Basic/{id}/_history")).Count}";
    }),

    // Possible replacements for the create precondition and the guarded DELETE.
    ("POST with If-None-Exist on one identifier: twice, then 20 in parallel on another", async s =>
    {
        (string one, string other) = (NewId(), NewId());
        Answer first = await s.CreateIfNoneExist(one);
        Answer second = await s.CreateIfNoneExist(one);
        Answer[] parallel = await Task.WhenAll(Enumerable.Range(1, 20).Select(_ => s.CreateIfNoneExist(other)));
        JsonNode? found = (await s.MustGet("Basic?_count=100&identifier=" + Uri.EscapeDataString("urn:example:attempt|" + other))).Json;
        return $"{first.Status}, then {second.Status}; parallel: {Statuses(parallel)}, resources found {found?["entry"]?.AsArray().Count ?? 0}";
    }),
    ("Transaction: PUT with ifNoneMatch * on an existing id", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        Answer transaction = await s.Transaction(Request("PUT", "Basic/" + id, Basic(id, "two", "a2"), "ifNoneMatch", "*"));
        return $"{Outcome(transaction)}; {await s.State(id)}";
    }),
    ("Transaction: DELETE with a stale ifMatch", async s =>
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        await s.MustReplace(first, Basic(id, "foreign", null));
        Answer transaction = await s.Transaction(Request("DELETE", "Basic/" + id, null, "ifMatch", first.IfMatch));
        return $"{Outcome(transaction)}; {await s.State(id)}";
    }),
    ("Transaction: PUT with a stale ifMatch, together with a create", async s =>
    {
        (string id, string created) = (NewId(), NewId());
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        await s.MustReplace(first, Basic(id, "foreign", null));
        Answer transaction = await s.Transaction(
            Request("PUT", "Basic/" + created, Basic(created, "new", "a2")),
            Request("PUT", "Basic/" + id, Basic(id, "late", "a2"), "ifMatch", first.IfMatch));
        return $"{Outcome(transaction)}; {await s.State(id)}; the create: {await s.State(created)}";
    }),
    ("Conditional DELETE by _id and identifier: after a foreign write, then without one", s => ConditionalDelete(s, _ => "identifier=" + Uri.EscapeDataString("urn:example:attempt|a1"))),
    // HAPI keeps meta.source only when store_meta_source_information is set; m2-probe.yml sets it to SOURCE_URI.
    ("Conditional DELETE by _id and _source: after a foreign write, then without one", s => ConditionalDelete(s, _ => "_source=" + Uri.EscapeDataString(Own))),
    ("Conditional DELETE by _id and _lastUpdated: after a foreign write, then without one", s => ConditionalDelete(s, ByLastUpdated)),
    ("20 races: foreign PUT with If-Match against a conditional DELETE by _lastUpdated", async s =>
    {
        int kept = 0, refused = 0, lost = 0;
        List<Answer> puts = [], deletes = [];
        List<string> afterErrors = [];
        for (int i = 0; i < 20; i++)
        {
            string id = NewId();
            Answer first = await s.MustPut(Basic(id, "one", "a1"));
            Answer[] raced = await Task.WhenAll(
                s.Put(Basic(id, "foreign", null), ifMatch: first.IfMatch, race: true),
                s.Delete($"Basic?_id={id}&{ByLastUpdated(first.Json)}", race: true));
            (Answer put, Answer delete) = (raced[0], raced[1]);
            string state = await s.State(id);
            _ = put.Status >= 300 ? refused++ : state.StartsWith("now", StringComparison.Ordinal) ? kept++ : lost++;
            puts.Add(put);
            deletes.Add(delete);
            if (IsServerError(put) || IsServerError(delete))
            {
                afterErrors.Add($"PUT {put.Status}, DELETE {delete.Status}: {state}");
            }
        }

        return $"foreign write accepted {kept + lost}, of these deleted {lost}; not accepted {refused}; "
            + $"PUT: {Statuses(puts)}{FirstServerError(puts)}; DELETE: {Statuses(deletes)}{FirstServerError(deletes)}"
            + (afterErrors.Count == 0 ? string.Empty : $"; state after each: {string.Join(", ", afterErrors)}");
    }),

    // Deletes, history and references.
    ("Delete, delete again, create again", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        Answer delete = await s.MustDelete(id);
        string absent = await s.State(id);
        Answer again = await s.Delete("Basic/" + id);
        Answer put = await s.Put(Basic(id, "two", "a2"));
        return $"DELETE {delete.Status}, {absent}, DELETE {again.Status}, PUT {put.Status}; history: {Entries(await s.History($"Basic/{id}/_history"))}";
    }),
    ("Instance history: 25 versions, _count=10", async s =>
    {
        string id = NewId();
        for (int i = 1; i <= 25; i++)
        {
            await s.MustPut(Basic(id, "t" + i, "a" + i));
        }

        List<string> texts = [.. (await s.History($"Basic/{id}/_history?_count=10")).Select(e => Text(e["resource"]))];
        IEnumerable<string> newestFirst = Enumerable.Range(1, 25).Reverse().Select(i => "t" + i);
        return $"{texts.Count} entries, all versions once and newest first: {YesNo(texts.SequenceEqual(newestFirst))}";
    }),
    ("System history with _since: one create and one delete", async s =>
    {
        string since = DateTimeOffset.UtcNow.AddSeconds(-1).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        await s.MustDelete(id);
        await Task.Delay(1500);
        List<JsonNode> mine = [.. (await s.History("_history?_since=" + Uri.EscapeDataString(since))).Where(e => e.ToJsonString().Contains(id, StringComparison.Ordinal))];
        return $"{mine.Count} of 2 entries: {Entries(mine)}";
    }),
    ("Reference to an absent Patient, then DELETE of a referenced Patient", async s =>
    {
        string patient = NewId();
        JsonObject basic = Basic(NewId(), "ref", "a1");
        basic["subject"] = new JsonObject { ["reference"] = "Patient/" + patient };
        Answer absent = await s.Put(basic);
        await s.MustPut(new JsonObject { ["resourceType"] = "Patient", ["id"] = patient, ["name"] = new JsonArray(new JsonObject { ["text"] = "Synthetic Patient" }) });
        await s.MustPut(basic);
        Answer delete = await s.Delete("Patient/" + patient);
        return $"PUT {absent.Status}, DELETE {delete.Status}";
    }),
];

List<Server> servers = [.. args.Select(argument => argument.Split('=', 2)).Select(parts => new Server(parts[0], parts[1]))];
Console.WriteLine($"| Check | {string.Join(" | ", servers.Select(server => server.Name))} |");
Console.WriteLine("| --- |" + string.Concat(servers.Select(_ => " --- |")));
int unobserved = 0;
foreach ((string name, Func<Server, Task<string>> observe) in checks)
{
    List<string> cells = [];
    foreach (Server server in servers)
    {
        try
        {
            cells.Add(await observe(server));
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or OperationCanceledException or JsonException)
        {
            unobserved++;
            cells.Add($"**NOT OBSERVED**: {e.Message}");
        }
    }

    Console.WriteLine($"| {name} | {string.Join(" | ", cells.Select(cell => cell.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ")))} |");
}

Console.WriteLine($"\n{checks.Length} checks on {servers.Count} servers, {unobserved} not observed.");
return unobserved == 0 ? 0 : 1;

// The form of the ids the bridge plans: a UUID, a dot and 26 base32 characters.
static string NewId() => Guid.NewGuid().ToString("D") + "." + string.Concat(RandomNumberGenerator.GetItems<char>("abcdefghijklmnopqrstuvwxyz234567", 26));

// The attempt id is written to all three places, so one resource shows which of them a server keeps. A write without an
// attempt id is a foreign one: another source, and none of the three.
static JsonObject Basic(string id, string text, string? attempt)
{
    var meta = new JsonObject { ["source"] = attempt is null ? Foreign : Own };
    var basic = new JsonObject { ["resourceType"] = "Basic", ["id"] = id, ["meta"] = meta, ["code"] = new JsonObject { ["text"] = text } };
    if (attempt is not null)
    {
        meta["extension"] = new JsonArray(new JsonObject { ["url"] = "https://example.org/attempt", ["valueString"] = attempt });
        meta["tag"] = new JsonArray(new JsonObject { ["system"] = "urn:example:attempt", ["code"] = attempt });
        basic["identifier"] = new JsonArray(new JsonObject { ["system"] = "urn:example:attempt", ["value"] = attempt });
    }

    return basic;
}

static JsonObject OnlyIn(string metaPlace, JsonObject basic)
{
    basic.Remove("identifier");
    basic["meta"]!.AsObject().Remove(metaPlace == "tag" ? "extension" : "tag");
    return basic;
}

static async Task<string> ConditionalDelete(Server s, Func<JsonNode?, string> criterion)
{
    List<string> seen = [];
    foreach (bool foreignWrite in new[] { true, false })
    {
        string id = NewId();
        Answer first = await s.MustPut(Basic(id, "one", "a1"));
        if (foreignWrite)
        {
            await s.MustReplace(first, Basic(id, "foreign", null));
        }

        Answer delete = await s.Delete($"Basic?_id={id}&{criterion(first.Json)}");
        seen.Add($"DELETE {StatusAndReason(delete)}, {await s.State(id)}");
    }

    return string.Join("; ", seen);
}

// The time of the version we wrote: a later write changes it, so it can stand in for the version.
static string ByLastUpdated(JsonNode? r) =>
    "_lastUpdated=" + Uri.EscapeDataString((string?)r?["meta"]?["lastUpdated"] ?? throw new InvalidOperationException("the answer has no meta.lastUpdated"));

static JsonObject Request(string method, string url, JsonObject? resource, string? precondition = null, string? value = null)
{
    var request = new JsonObject { ["method"] = method, ["url"] = url };
    if (precondition is not null)
    {
        request[precondition] = value;
    }

    var entry = new JsonObject { ["request"] = request };
    if (resource is not null)
    {
        entry["resource"] = resource;
    }

    return entry;
}

static string Outcome(Answer transaction) =>
    transaction.Json?["entry"] is JsonArray entries
        ? $"{transaction.Status}, entries {string.Join(", ", entries.Select(e => (string?)e?["response"]?["status"]))}"
        : StatusAndReason(transaction);

static bool IsServerError(Answer answer) => answer.Status >= 500;

static string FirstServerError(List<Answer> answers) =>
    answers.Find(IsServerError) is { } error ? $", first server error: {StatusAndReason(error)}" : string.Empty;

// A refusal is a result here, so its reason belongs in the table.
static string StatusAndReason(Answer answer) => answer.Status < 400 ? $"{answer.Status}" : $"{answer.Status} ({answer.Start})";

static string Markers(JsonNode? r) =>
    $"extension {List(r?["meta"]?["extension"], "valueString")}, tag [{Tags(r)}], identifier {List(r?["identifier"], "value")}";
static string Tags(JsonNode? r) => string.Join("+", Values(r?["meta"]?["tag"], "code"));
static string List(JsonNode? array, string property) => $"[{string.Join("+", Values(array, property))}]";
static IEnumerable<string?> Values(JsonNode? array, string property) => (array?.AsArray() ?? []).Select(item => (string?)item?[property]);
static string Source(JsonNode? r) => (string?)r?["meta"]?["source"] is { Length: > 0 } source ? $"'{source}'" : "none";
static string Version(JsonNode? r) => (string?)r?["meta"]?["versionId"] ?? throw new InvalidOperationException("a resource has no meta.versionId");
static string Stated(JsonNode? value) => value?.ToString() ?? "not stated";
static string Text(JsonNode? r) => (string?)r?["code"]?["text"] ?? "-";
static string YesNo(bool value) => value ? "yes" : "no";
static string Statuses(IEnumerable<Answer> answers) => string.Join(", ", answers.CountBy(a => a.Status).OrderBy(g => g.Key).Select(g => $"{g.Value} x {g.Key}"));
static string Entries(IEnumerable<JsonNode> entries) => string.Join(", ", entries.Select(e => $"{e["request"]?["method"]} v{(string?)e["resource"]?["meta"]?["versionId"] ?? (string?)e["response"]?["etag"] ?? throw new InvalidOperationException("a history entry has no version")}"));

internal sealed record Answer(int Status, string? ETag, JsonNode? Json, string Body)
{
    public string IfMatch => ETag ?? throw new InvalidOperationException("the server returned no ETag");

    /// <summary>The start of the body, which holds the reason of a refusal. All data here is synthetic.</summary>
    public string Start => Body[..Math.Min(Body.Length, 300)];
}

internal sealed class Server(string name, string baseUrl)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Uri _base = new(baseUrl.TrimEnd('/') + "/");

    public string Name => name;

    public Task<Answer> Get(string path) => Send(HttpMethod.Get, path);

    public Task<Answer> Put(JsonObject resource, string? ifMatch = null, string? ifNoneMatch = null, bool race = false) =>
        Send(HttpMethod.Put, $"{resource["resourceType"]}/{resource["id"]}", resource, ifMatch, ifNoneMatch, race: race);

    public Task<Answer> Delete(string path, string? ifMatch = null, bool race = false) =>
        Send(HttpMethod.Delete, path, ifMatch: ifMatch, race: race);

    /// <summary>A create with a server-assigned id, which the server should skip when the identifier exists already.</summary>
    public Task<Answer> CreateIfNoneExist(string identifier) => Send(
        HttpMethod.Post,
        "Basic",
        new JsonObject
        {
            ["resourceType"] = "Basic",
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = "urn:example:attempt", ["value"] = identifier }),
            ["code"] = new JsonObject { ["text"] = "one" },
        },
        ifNoneExist: "identifier=urn:example:attempt|" + identifier);

    public Task<Answer> Transaction(params JsonNode[] entries) => Send(
        HttpMethod.Post,
        string.Empty,
        new JsonObject { ["resourceType"] = "Bundle", ["type"] = "transaction", ["entry"] = new JsonArray(entries) });

    public async Task<Answer> MustGet(string path) => Must(await Get(path), "GET " + path);

    public async Task<Answer> MustPut(JsonObject resource) => Must(await Put(resource), "preparing PUT");

    /// <summary>A write that has to make a newer version, because a stale precondition is tested after it.</summary>
    public async Task<Answer> MustReplace(Answer first, JsonObject resource, string? ifMatch = null)
    {
        Answer second = Must(await Put(resource, ifMatch), "preparing PUT");
        return second.IfMatch != first.IfMatch ? second : throw new InvalidOperationException("the preparing PUT made no newer version");
    }

    /// <summary>A delete that has to take effect, because what follows is about a deleted resource.</summary>
    public async Task<Answer> MustDelete(string id)
    {
        Answer delete = Must(await Delete("Basic/" + id), "preparing DELETE");
        string state = await State(id);
        return state.StartsWith("GET", StringComparison.Ordinal) ? delete : throw new InvalidOperationException($"the preparing DELETE left the resource: {state}");
    }

    /// <summary>
    /// What a read returns now: whether a refused or accepted write really had that effect. Only 404 and 410 show absence.
    /// </summary>
    public async Task<string> State(string id)
    {
        Answer get = await Get("Basic/" + id);
        return get.Status switch
        {
            200 when get.Json?["code"]?["text"] is { } text && get.Json["meta"]?["versionId"] is { } version => $"now '{text}' v{version}",
            404 or 410 => $"GET {get.Status}",
            _ => throw new InvalidOperationException($"a read to see the state answered {get.Status}: {get.Start}"),
        };
    }

    public async Task<List<JsonNode>> History(string path)
    {
        List<JsonNode> entries = [];
        string? next = path;
        for (int page = 0; next is not null; page++)
        {
            if (page == 50)
            {
                throw new InvalidOperationException("the history has more than 50 pages");
            }

            JsonNode? bundle = (await MustGet(next)).Json;
            entries.AddRange((bundle?["entry"]?.AsArray() ?? []).OfType<JsonNode>());
            string? link = (string?)(bundle?["link"]?.AsArray() ?? []).FirstOrDefault(l => (string?)l?["relation"] == "next")?["url"];

            // A server in a container can write its links with a host and port that only it can reach.
            next = link is null ? null : new Uri(_base, link).PathAndQuery;
        }

        return entries;
    }

    private static Answer Must(Answer answer, string what) =>
        answer.Status is >= 200 and < 300 ? answer : throw new InvalidOperationException($"{what} answered {answer.Status}: {answer.Start}");

    /// <param name="race">Only for the race row: a 5xx is part of its result and is counted, not thrown.</param>
    private async Task<Answer> Send(
        HttpMethod method,
        string path,
        JsonNode? body = null,
        string? ifMatch = null,
        string? ifNoneMatch = null,
        string? ifNoneExist = null,
        bool race = false)
    {
        // The FHIR base itself is posted to without a trailing slash.
        using var request = new HttpRequestMessage(method, path.Length == 0 ? new Uri(_base.AbsoluteUri.TrimEnd('/')) : new Uri(_base, path));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/fhir+json"));
        request.Headers.Add("Prefer", "return=representation");
        if (ifMatch is not null)
        {
            request.Headers.Add("If-Match", ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.Add("If-None-Match", ifNoneMatch);
        }

        if (ifNoneExist is not null)
        {
            request.Headers.Add("If-None-Exist", ifNoneExist);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/fhir+json");
        }

        using HttpResponseMessage response = await Http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        int status = (int)response.StatusCode;
        bool json = response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) == true;
        var answer = new Answer(status, response.Headers.ETag?.ToString(), json && text.Length > 0 ? JsonNode.Parse(text) : null, text);
        return status < 500 || race ? answer : throw new InvalidOperationException($"{method} answered {status}: {answer.Start}");
    }
}
