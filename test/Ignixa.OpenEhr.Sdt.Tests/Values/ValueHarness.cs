// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Values;

/// <summary>
/// Reads, writes and round-trips one element value through the real pipeline: the fields are FLAT keys relative to the
/// element (<c>"|magnitude"</c>, <c>"/_normal_range/lower|magnitude"</c>, <c>""</c> for the bare value), staged by the
/// FLAT reader and binder, then read by the value descriptors. Equality is canonical JSON equality.
/// </summary>
internal static class ValueHarness
{
    /// <summary>The diagnostic path the harness gives each value.</summary>
    public const string ValuePath = "/value";

    /// <summary>The JSON containers enclosing an element value in a composition: composition, content, cluster, items, element.</summary>
    public const int ValueDepth = 5;

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Reads <paramref name="element"/>'s value from <paramref name="fields"/>, a JSON object of relative keys.</summary>
    public static ValueRead Read(
        string element, string fields, SdtFormatOptions? options = null, string? language = null, WebTemplate? template = null, string root = ValueBox.Root, SdtValueSlot? slot = null) =>
        ReadFlat(element, Prefixed(root + element, fields), options, language, template ?? ValueBox.Template, slot);

    /// <summary>Reads the value of <paramref name="element"/> from a whole STRUCTURED document.</summary>
    public static ValueRead ReadStructured(string element, string structured, SdtFormatOptions? options = null, WebTemplate? template = null) =>
        ReadDocument(element, structured, options, null, template ?? ValueBox.Template, null, SdtStaging.Structured);

    /// <summary>Reads the value of <paramref name="element"/> from a whole FLAT document.</summary>
    public static ValueRead ReadFlat(string element, string flat, SdtFormatOptions? options, string? language, WebTemplate template, SdtValueSlot? slot = null) =>
        ReadDocument(element, flat, options, language, template, slot, SdtStaging.Flat);

    private static ValueRead ReadDocument(
        string element, string json, SdtFormatOptions? options, string? language, WebTemplate template, SdtValueSlot? slot, Func<JsonElement, WebTemplate, SdtFormatOptions?, SdtStagingResult> stage)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 1024 });
        return ReadParsed(element, document.RootElement, options, language, template, slot, stage);
    }

    /// <summary>Stages an already parsed document and reads <paramref name="element"/>'s value, for allocation probes that exclude parsing.</summary>
    public static ValueRead ReadParsed(
        string element, JsonElement root, SdtFormatOptions? options, string? language, WebTemplate template, SdtValueSlot? slot, Func<JsonElement, WebTemplate, SdtFormatOptions?, SdtStagingResult> stage)
    {
        SdtStagingResult staged = stage(root, template, options);
        if (!staged.IsSuccess)
        {
            return new ValueRead(null, staged.Issue, [], staged.Ledger);
        }

        SdtStagedObject value = Find(staged.Document.Root, element) ?? throw new InvalidOperationException("No staged value for " + element);
        slot ??= SdtValueSlot.ForValueNode(value.Node!, value.RmType).ShouldNotBeNull();
        var scope = new SdtValueScope(staged.Ledger, language);
        try
        {
            SdtValueInput input = SdtValueInput.FromStaged(value, ValuePath, ValueDepth, staged.Ledger);
            return new ValueRead(SdtValueCodec.Read(input, slot, scope), null, scope.Warnings, staged.Ledger);
        }
        catch (SdtRefusalException refusal)
        {
            return new ValueRead(null, refusal.Issue, scope.Warnings, staged.Ledger);
        }
    }

    /// <summary>Writes <paramref name="value"/> as the value of <paramref name="element"/>.</summary>
    public static SdtValueEmission Write(string element, object value, WebTemplate? template = null, SdtFormatOptions? options = null)
    {
        WebTemplateNode node = Node(template ?? ValueBox.Template, element);
        SdtValueSlot slot = SdtValueSlot.ForValueNode(node, RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? info) ? info.RmName : node.RmType).ShouldNotBeNull();
        return SdtValueCodec.Write(value, slot, new SdtValueScope(new SdtLedger(options ?? new SdtFormatOptions())));
    }

    /// <summary>Returns the emitted fields as relative keys with their JSON values, a fragment as its canonical JSON.</summary>
    public static string[] Keys(SdtValueEmission emission) =>
        [.. emission.Fields.Select(field => field.Key + " " + Token(field.Value))];

    /// <summary>
    /// Writes <paramref name="value"/>, reads the emitted fields back (or, when the value needs a fragment, its
    /// <c>|raw</c> at the slot) and asserts canonical JSON equality; returns the emitted keys.
    /// </summary>
    public static string[] RoundTrip(string element, object value, WebTemplate? template = null, string root = ValueBox.Root)
    {
        template ??= ValueBox.Template;
        SdtValueEmission emission = Write(element, value, template);
        string flat = emission.RequiresFragment
            ? Document([(root + element + "|raw", OpenEhrJson.Serialize(value))])
            : Document([.. emission.Fields.Select(field => (root + element + field.Key, Token(field.Value)))]);
        ValueRead read = ReadFlat(element, flat, null, null, template);
        read.Issue.ShouldBeNull();
        Json(read.Value!).ShouldBe(Json(value));
        return emission.RequiresFragment ? ["|raw"] : Keys(emission);
    }

    public static string Json(object value) => OpenEhrJson.Serialize(value);

    public static WebTemplateNode Node(WebTemplate template, string id) => template.Tree.SelfAndDescendants().First(node => node.Id == id);

    /// <summary>An error issue at <paramref name="path"/> with the fixed message of <paramref name="code"/>.</summary>
    public static SdtIssue Issue(string code, string message, int? ordinal, string path = ValuePath, SdtIssueKind? kind = null, (int Start, int Length)? span = null) =>
        new(path, code, message, SdtIssueSeverity.Error, kind, span is { } s ? new SdtSpan(s.Start, s.Length) : null, ordinal);

    private static SdtStagedObject? Find(SdtStagedObject staged, string element)
    {
        if (staged.Node?.Id == element && (staged.Role == SdtStagedObjectRole.Value || staged.Node.Kind != WebTemplateNodeKind.ElementValue))
        {
            return staged;
        }

        foreach (SdtStagedObject child in staged.Children)
        {
            if (Find(child, element) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static string Prefixed(string prefix, string fields)
    {
        using JsonDocument relative = JsonDocument.Parse(fields, new JsonDocumentOptions { MaxDepth = 1024 });
        return Document([.. relative.RootElement.EnumerateObject().Select(property => (prefix + property.Name, property.Value.GetRawText()))]);
    }

    private static string Document(IEnumerable<(string Key, string Json)> properties)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach ((string key, string json) in properties)
            {
                writer.WritePropertyName(key);
                writer.WriteRawValue(json, skipInputValidation: true);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Token(SdtValueToken token)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            token.WriteTo(writer, ValuePath);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
