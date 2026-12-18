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
using Ignixa.OpenEhr.Sdt.Tests.Values;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary>
/// Reads, writes and round-trips one helper object (a party, participation, link, reference, ...) through the real
/// pipeline: fields relative to the object's key (<c>"|name"</c>, <c>"/_identifier:0|id"</c>) are staged by the FLAT
/// reader and binder against the minimal action template, then read by the object codec of the target's slot.
/// </summary>
internal static class ObjectHarness
{
    /// <summary>The participation-mode term the oracle's captures use, supplied as caller data (openEHR terminology, group participation mode).</summary>
    public static readonly SdtTerminologyRow NotSpecified = new("participation mode", "en", "193", "not specified");

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static WebTemplate Template { get; } = WebTemplateTrees.Generate(OptFixtures.MinimalAction);

    /// <summary>Returns options whose terminology rows are <paramref name="rows"/>.</summary>
    public static SdtFormatOptions Rows(params SdtTerminologyRow[] rows) => new() { TerminologyRows = [.. rows] };

    /// <summary>Reads the object at <paramref name="target"/> from <paramref name="fields"/>, a JSON object of keys relative to its prefix.</summary>
    public static ValueRead Read(
        ObjectTarget target, string fields, SdtFormatOptions? options = null, SdtReferenceDefaults? references = null, bool partySelf = false, string? language = "en")
    {
        using JsonDocument relative = JsonDocument.Parse(fields);
        string flat = Document([.. relative.RootElement.EnumerateObject().Select(property => (target.Prefix + property.Name, property.Value.GetRawText()))]);
        return ReadFlat(target, flat, options, references, partySelf, language);
    }

    /// <summary>Reads the object at <paramref name="target"/> from a whole FLAT document.</summary>
    public static ValueRead ReadFlat(
        ObjectTarget target, string flat, SdtFormatOptions? options = null, SdtReferenceDefaults? references = null, bool partySelf = false, string? language = "en")
    {
        using JsonDocument document = JsonDocument.Parse(flat);
        SdtStagingResult staged = SdtStaging.Flat(document.RootElement, Template, options);
        if (!staged.IsSuccess)
        {
            return new ValueRead(null, staged.Issue, [], staged.Ledger);
        }

        var scope = new SdtValueScope(staged.Ledger, language) { References = references ?? SdtReferenceDefaults.None };
        try
        {
            SdtValueInput input = Input(target, staged.Document.Root, staged.Ledger);
            return new ValueRead(SdtValueCodec.Read(input, Slot(target, partySelf), scope), null, scope.Warnings, staged.Ledger);
        }
        catch (SdtRefusalException refusal)
        {
            return new ValueRead(null, refusal.Issue, scope.Warnings, staged.Ledger);
        }
    }

    /// <summary>Writes <paramref name="value"/> for <paramref name="target"/>.</summary>
    public static SdtValueEmission Write(ObjectTarget target, object value, SdtFormatOptions? options = null, bool partySelf = false, string? language = "en") =>
        SdtValueCodec.Write(value, Slot(target, partySelf), new SdtValueScope(new SdtLedger(options ?? new SdtFormatOptions()), language));

    /// <summary>Returns the emitted fields as relative keys with their JSON values.</summary>
    public static string[] Keys(SdtValueEmission emission) => [.. emission.Fields.Select(field => field.Key + " " + Token(field.Value))];

    /// <summary>
    /// Writes <paramref name="value"/>, reads the emitted fields back (or its <c>|raw</c> when the value needs a fragment)
    /// and asserts canonical JSON equality; returns the emitted keys.
    /// </summary>
    public static string[] RoundTrip(ObjectTarget target, object value, SdtFormatOptions? options = null, bool partySelf = false)
    {
        SdtValueEmission emission = Write(target, value, options, partySelf);
        string flat = emission.RequiresFragment
            ? Document([(target.Prefix + "|raw", OpenEhrJson.Serialize(value))])
            : Document([.. emission.Fields.Select(field => (target.Prefix + field.Key, Token(field.Value)))]);
        ValueRead read = ReadFlat(target, flat, options, partySelf: partySelf);
        read.Issue.ShouldBeNull();
        ValueHarness.Json(read.Value!).ShouldBe(ValueHarness.Json(value));
        return emission.RequiresFragment ? ["|raw"] : Keys(emission);
    }

    /// <summary>An error issue at the target's path with the fixed message of <paramref name="code"/>.</summary>
    public static SdtIssue Issue(ObjectTarget target, string code, string message, int? ordinal, SdtIssueKind? kind = null, (int Start, int Length)? span = null) =>
        new(target.Path, code, message, SdtIssueSeverity.Error, kind, span is { } s ? new SdtSpan(s.Start, s.Length) : null, ordinal);

    public static SdtValueSlot Slot(ObjectTarget target, bool partySelf = false) =>
        SdtValueSlot.Of(RmTypeRegistry.Get(target.OwnerType).FindAttribute(target.Attribute)!, target.LogicalType).ShouldNotBeNull() with { IsPartySelf = partySelf };

    public static CodePhrase Phrase(string terminology, string code) => new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    public static DvCodedText Coded(string terminology, string code, string value) => new() { Value = value, DefiningCode = Phrase(terminology, code) };

    public static PartyRef Reference(string id, string? scheme, string space, string type) => new()
    {
        Namespace = space,
        Type = type,
        Id = scheme is null ? new HierObjectId { Value = id } : new GenericId { Value = id, Scheme = scheme },
    };

    private static SdtValueInput Input(ObjectTarget target, SdtStagedObject root, SdtLedger ledger)
    {
        SdtStagedObject owner = target.OwnerPath.Aggregate(root, (current, attribute) => current.Children.First(child => child.Step!.Attribute == attribute));
        return target.IsNode
            ? SdtValueInput.FromStaged(owner.Children.First(child => child.Step!.Attribute == target.Attribute), target.Path, 2, ledger)
            : SdtValueInput.FromAttribute(owner.FieldsByAttribute(ledger).GetValueOrDefault((target.Attribute, target.Index)) ?? [], target.Path, 2, ledger);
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
            token.WriteTo(writer, "/");
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
