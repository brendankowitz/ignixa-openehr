// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Tests.Context;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// Reads and writes whole compositions through the public <see cref="FlatFormat"/> and <see cref="StructuredFormat"/>,
/// and renders canonical JSON in a normalized form (object members sorted, compact) so literal expectations compare as
/// strings with readable differences.
/// </summary>
internal static class CompositionHarness
{
    public static readonly FlatFormat Flat = new();
    public static readonly StructuredFormat Structured = new();

    private static readonly ConcurrentDictionary<string, WebTemplate> Templates = new(StringComparer.Ordinal);

    /// <summary>Options whose clock is fixed at <see cref="ContextHarness.Now"/>.</summary>
    public static SdtFormatOptions Options(SdtFormatOptions? options = null) => (options ?? new SdtFormatOptions()) with { Clock = new CountingClock(ContextHarness.Now) };

    public static WebTemplate Template(string opt) => Templates.GetOrAdd(opt, static path => WebTemplateTrees.Generate(path));

    public static SdtReadResult ReadFlat(WebTemplate template, string json, SdtFormatOptions? options = null)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        return Flat.Read(document.RootElement, template, Options(options));
    }

    public static SdtReadResult ReadStructured(WebTemplate template, string json, SdtFormatOptions? options = null)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
        return Structured.Read(document.RootElement, template, Options(options));
    }

    /// <summary>Writes <paramref name="composition"/> as FLAT and returns the JSON text.</summary>
    public static string WriteFlat(WebTemplate template, Rm.Composition composition, SdtFormatOptions? options = null) =>
        Flat.Write(composition, template, Options(options)).GetRawText();

    /// <summary>Writes <paramref name="composition"/> as STRUCTURED and returns the JSON text.</summary>
    public static string WriteStructured(WebTemplate template, Rm.Composition composition, SdtFormatOptions? options = null) =>
        Structured.Write(composition, template, Options(options)).GetRawText();

    /// <summary>The refusal of writing <paramref name="composition"/> in <paramref name="structured"/> or FLAT form.</summary>
    public static SdtIssue WriteRefusal(WebTemplate template, Rm.Composition composition, bool structured = false, SdtFormatOptions? options = null)
    {
        SdtWriteException refusal = Should.Throw<SdtWriteException>(() => (structured ? (Func<JsonElement>)(() => Structured.Write(composition, template, Options(options))) : () => Flat.Write(composition, template, Options(options)))());
        refusal.InnerException.ShouldBeNull();
        refusal.Message.ShouldBe(refusal.Issue.Message);
        return refusal.Issue;
    }

    /// <summary>Returns the composition of a successful read, failing with its refusal otherwise.</summary>
    public static Rm.Composition Accepted(this SdtReadResult result)
    {
        if (!result.IsSuccess)
        {
            throw new ShouldAssertException("Refused: " + result.Issues[0]);
        }

        return result.Composition;
    }

    /// <summary>Returns the refusal of a read, failing if it succeeded.</summary>
    public static SdtIssue Refused(this SdtReadResult result)
    {
        result.IsSuccess.ShouldBeFalse();
        return result.Issues.ShouldHaveSingleItem();
    }

    /// <summary>The warnings of a read as <c>code path</c> lines.</summary>
    public static string[] Warnings(this SdtReadResult result) => [.. result.Issues.Select(issue => issue.Code + " " + issue.Path)];

    /// <summary>The normalized canonical JSON of an RM object.</summary>
    public static string Canonical(object value) => Normalize(OpenEhrJson.Serialize(value));

    /// <summary>Normalizes JSON text: object members sorted ordinally, compact.</summary>
    public static string Normalize(string json) => Sorted(JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 512 }))?.ToJsonString() ?? "null";

    /// <summary>Reads canonical JSON into a typed composition.</summary>
    public static Rm.Composition Parse(string canonical) => (Rm.Composition)OpenEhrJson.Deserialize(canonical, "COMPOSITION");

    /// <summary>An error issue with the fixed message of <paramref name="code"/>.</summary>
    public static SdtIssue Issue(string code, string message, string path = "/", int? ordinal = null, SdtIssueKind? kind = null, (int Start, int Length)? span = null) =>
        new(path, code, message, SdtIssueSeverity.Error, kind, span is { } s ? new SdtSpan(s.Start, s.Length) : null, ordinal);

    /// <summary>Returns the relative path of a fixture file under the test output directory.</summary>
    public static string Text(string relativePath) => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. relativePath.Split('/')]), Encoding.UTF8);

    /// <summary>The first whole-occurrence fragment (<c>|raw</c> object) of a written FLAT or STRUCTURED document, depth first.</summary>
    public static JsonObject RawFragment(JsonNode document) => TryRawFragment(document) ?? throw new ShouldAssertException("No fragment.");

    private static JsonObject? TryRawFragment(JsonNode node) => node switch
    {
        JsonObject obj => obj.FirstOrDefault(property => property.Key.EndsWith("|raw", StringComparison.Ordinal) && property.Value is JsonObject).Value?.AsObject()
            ?? obj.Select(property => property.Value is null ? null : TryRawFragment(property.Value)).FirstOrDefault(found => found is not null),
        JsonArray array => array.Select(item => item is null ? null : TryRawFragment(item)).FirstOrDefault(found => found is not null),
        _ => null,
    };

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(property => property.Key, StringComparer.Ordinal)
            .Select(property => KeyValuePair.Create(property.Key, Sorted(property.Value)))),
        JsonArray array => new JsonArray([.. array.Select(Sorted)]),
        null => null,
        _ => JsonNode.Parse(node.ToJsonString()),
    };
}
