// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

// Observes how FHIR servers treat the writes that the FHIR bridge (ADR 2613, M2) depends on, side by side.
//   dotnet run probe/m2/target.cs -- "<name>=<FHIR base URL>" ["<name>=<FHIR base URL>" ...]
// It writes synthetic resources with new random ids. It prints one Markdown row per check and one column per server.
// It records what a server does and does not judge it. Exit code 1: at least one check could not be observed, because a
// request failed, a server answered 5xx, or a write that only prepares the check was refused.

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
        return $"{capability["software"]?["name"]} {capability["software"]?["version"]}, FHIR {capability["fhirVersion"]}; Basic: "
            + $"versioning={basic?["versioning"]}, readHistory={basic?["readHistory"]}, updateCreate={basic?["updateCreate"]}";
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
        none["meta"]!.AsObject().Remove("source");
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
        Answer current = await s.Put(Basic(id, "two", "a2"), ifMatch: first.IfMatch);
        Answer stale = await s.Put(Basic(id, "late", "a3"), ifMatch: first.IfMatch);
        return $"current {current.Status}, stale {stale.Status}; {await s.State(id)}";
    }),
    ("Create precondition: PUT with If-None-Match: *", async s =>
    {
        string id = NewId();
        Answer absent = await s.Put(Basic(id, "one", "a1"), ifNoneMatch: "*");
        Answer existing = await s.Put(Basic(id, "two", "a2"), ifNoneMatch: "*");
        return $"absent {absent.Status}, existing {existing.Status}; {await s.State(id)}";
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
        await s.MustPut(Basic(id, "two", "a2"));
        Answer delete = await s.Delete("Basic/" + id, first.IfMatch);
        return $"DELETE {delete.Status}; {await s.State(id)}";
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
        await s.MustDelete("Basic/" + id);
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

    // Deletes, history and references.
    ("Delete, delete again, create again", async s =>
    {
        string id = NewId();
        await s.MustPut(Basic(id, "one", "a1"));
        Answer delete = await s.Delete("Basic/" + id);
        Answer get = await s.Get("Basic/" + id);
        Answer again = await s.Delete("Basic/" + id);
        Answer put = await s.Put(Basic(id, "two", "a2"));
        return $"DELETE {delete.Status}, GET {get.Status}, DELETE {again.Status}, PUT {put.Status}; history: {Entries(await s.History($"Basic/{id}/_history"))}";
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
        await s.MustDelete("Basic/" + id);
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

static string Markers(JsonNode? r) =>
    $"extension {List(r?["meta"]?["extension"], "valueString")}, tag [{Tags(r)}], identifier {List(r?["identifier"], "value")}";
static string Tags(JsonNode? r) => string.Join("+", Values(r?["meta"]?["tag"], "code"));
static string List(JsonNode? array, string property) => $"[{string.Join("+", Values(array, property))}]";
static IEnumerable<string?> Values(JsonNode? array, string property) => (array?.AsArray() ?? []).Select(item => (string?)item?[property]);
static string Source(JsonNode? r) => (string?)r?["meta"]?["source"] is { Length: > 0 } source ? $"'{source}'" : "none";
static string Version(JsonNode? r) => (string?)r?["meta"]?["versionId"] ?? "?";
static string Text(JsonNode? r) => (string?)r?["code"]?["text"] ?? "-";
static string YesNo(bool value) => value ? "yes" : "no";
static string Statuses(IEnumerable<Answer> answers) => string.Join(", ", answers.CountBy(a => a.Status).OrderBy(g => g.Key).Select(g => $"{g.Value} x {g.Key}"));
static string Entries(IEnumerable<JsonNode> entries) => string.Join(", ", entries.Select(e => $"{e["request"]?["method"]} v{(string?)e["resource"]?["meta"]?["versionId"] ?? (string?)e["response"]?["etag"] ?? "?"}"));

internal sealed record Answer(int Status, string? ETag, JsonNode? Json)
{
    public string IfMatch => ETag ?? throw new InvalidOperationException("the server returned no ETag");
}

internal sealed class Server(string name, string baseUrl)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Uri _base = new(baseUrl.TrimEnd('/') + "/");

    public string Name => name;

    public Task<Answer> Get(string path) => Send(HttpMethod.Get, path);

    public Task<Answer> Put(JsonObject resource, string? ifMatch = null, string? ifNoneMatch = null) =>
        Send(HttpMethod.Put, $"{resource["resourceType"]}/{resource["id"]}", resource, ifMatch, ifNoneMatch);

    public Task<Answer> Delete(string path, string? ifMatch = null) => Send(HttpMethod.Delete, path, ifMatch: ifMatch);

    public async Task<Answer> MustGet(string path) => Must(await Get(path), "GET " + path);

    public async Task<Answer> MustPut(JsonObject resource) => Must(await Put(resource), "preparing PUT");

    public async Task MustDelete(string path) => Must(await Delete(path), "preparing DELETE");

    /// <summary>What a read returns now: whether a refused or accepted write really had that effect.</summary>
    public async Task<string> State(string id)
    {
        Answer get = await Get("Basic/" + id);
        return get.Status == 200 ? $"now '{get.Json?["code"]?["text"]}' v{get.Json?["meta"]?["versionId"]}" : $"GET {get.Status}";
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
        answer.Status is >= 200 and < 300 ? answer : throw new InvalidOperationException($"{what} answered {answer.Status}");

    private async Task<Answer> Send(HttpMethod method, string path, JsonNode? body = null, string? ifMatch = null, string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(_base, path));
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

        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/fhir+json");
        }

        using HttpResponseMessage response = await Http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        int status = (int)response.StatusCode;
        if (status >= 500)
        {
            throw new InvalidOperationException($"{method} answered {status}: {text[..Math.Min(text.Length, 200)]}");
        }

        return new Answer(status, response.Headers.ETag?.ToString(), text.Length == 0 ? null : JsonNode.Parse(text));
    }
}
