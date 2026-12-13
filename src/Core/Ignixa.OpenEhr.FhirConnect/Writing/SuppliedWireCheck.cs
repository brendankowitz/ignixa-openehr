// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The check a supplied Bundle entry passes before anything else reads it: the projection, admission, claim decoding
/// and the dom-5 label lift all run only on input it accepted, which is at most <see cref="MaxSuppliedJsonBytes"/>.
/// </summary>
internal static class SuppliedWireCheck
{
    /// <summary>
    /// The most JSON a supplied entry may hold: UTF-8 bytes as System.Text.Json's default writer emits the resource
    /// (non-ASCII and HTML-sensitive characters escaped, no indentation). Every pass after the check is linear in it.
    /// </summary>
    internal const int MaxSuppliedJsonBytes = 16 * 1024 * 1024;

    // The writer's default depth limit: recovering claims writes through the whole entry, recursively for programmatic nodes.
    private const int MaxClaimRecoveryDepth = 1000;

    // JsonObject/JsonArray.WriteTo forward these options to their materialized children and stream unexpanded
    // JsonElements directly. A customized JsonValue must obtain its converter here, not from caller metadata.
    private static readonly JsonSerializerOptions WireOptions = new() { TypeInfoResolver = new ScalarResolver() };

    private sealed class ScalarResolver : IJsonTypeInfoResolver
    {
        private readonly DefaultJsonTypeInfoResolver _builtIns = new();

        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            var scalar = Nullable.GetUnderlyingType(type) ?? type;
            return !scalar.IsEnum && Type.GetTypeCode(scalar) is >= TypeCode.Boolean and <= TypeCode.String
                || scalar == typeof(Uri) || scalar == typeof(Guid) || scalar == typeof(Version)
                || scalar == typeof(DateOnly) || scalar == typeof(TimeOnly) || scalar == typeof(DateTimeOffset)
                || scalar == typeof(TimeSpan) || scalar == typeof(Half) || scalar == typeof(Int128)
                || scalar == typeof(UInt128) || scalar == typeof(JsonElement)
                ? _builtIns.GetTypeInfo(type, options) : null;
        }
    }

    /// <summary>
    /// Returns why a supplied resource cannot be published as a top-level Bundle entry, or null.
    /// <list type="bullet">
    /// <item>Depth: like the writer, it is charged at its emitted depth (the Bundle object, entry array and entry object
    /// enclose it), and <see cref="FhirJson"/> opens at most <see cref="FhirTargetWriter.MaxJsonContainers"/> containers.</item>
    /// <item>Size: at most <see cref="MaxSuppliedJsonBytes"/> as written, so no later pass can be driven by repeated
    /// members, wide containers or long text past that bound.</item>
    /// <item>Wire form: text must be well-formed UTF-16, property names included, and numbers finite.</item>
    /// </list>
    /// Every container counts, known to R4 or not. The resource is first written into a sink that keeps nothing and
    /// stops at the first limit it meets, so the check's own work is bounded by the limits, also for programmatic nodes:
    /// a node the caller parsed and has not yet expanded is written from its parsed form, without being materialized.
    /// Only within the limits is the node walked. A container the caller has already materialized was expanded by the
    /// caller, whose parse and expansion this check cannot bound.
    /// </summary>
    public static WriteFailure? Unfit(JsonObject resource) => Check(resource);

    /// <summary>
    /// Returns whether the root members of an entry <see cref="Unfit"/> refused can be read with bounded work, so that
    /// its identity claims can be recovered. Reading a member of a parsed root that was never expanded expands all of
    /// them, so they are read only when the whole entry writes within <see cref="MaxSuppliedJsonBytes"/> (and the
    /// writer's own 1,000-level limit), which bounds that expansion, or when the write stopped at a CLR value: such a
    /// value can only have been attached to objects that are already expanded, the root included. Otherwise (an
    /// oversized or very deep entry, or parsed text that cannot be transcoded) the claims cannot be established.
    /// </summary>
    public static bool RootReadable(JsonObject resource)
    {
        var sink = new BoundedSink(MaxSuppliedJsonBytes);
        using var writer = new Utf8JsonWriter(sink, new JsonWriterOptions { MaxDepth = MaxClaimRecoveryDepth });
        try
        {
            resource.WriteTo(writer, WireOptions);
            writer.Flush();
            return sink.Written <= MaxSuppliedJsonBytes;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or NotSupportedException)
        {
            // A CLR value the serializer refused (a non-finite number, an unsupported type, a cycle).
            return !sink.Exceeded && writer.CurrentDepth < MaxClaimRecoveryDepth;
        }
        catch (InvalidOperationException)
        {
            return false; // Past the size or depth limit, or parsed text that cannot be transcoded.
        }
    }

    /// <summary>
    /// Reads a supplied value as JSON string text in the wire form the projection admits it in (a CLR <c>char</c> or
    /// <c>Uri</c> as its serialized text), without the projection. <paramref name="text"/> is null for a value that is
    /// not a string. Returns false when the value has no faithful wire form, so it cannot be known what it names.
    /// </summary>
    public static bool TryReadWireString(JsonNode? value, out string? text)
    {
        text = null;
        if (value is not JsonValue scalar)
        {
            return true;
        }

        try
        {
            var parsed = scalar.TryGetValue<JsonElement>(out var element);
            if (!parsed && PrimitiveText.IsNonFiniteNumber(scalar))
            {
                return true; // A number, not text, though it has no wire form either.
            }

            // RootReadable may have stopped at a refused CLR sibling before it reached this claim.
            if (Write(scalar, MaxClaimRecoveryDepth) is not null)
            {
                return false;
            }

            if (parsed)
            {
                text = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
                return true;
            }

            if (scalar.TryGetValue(out text))
            {
                return PrimitiveText.IsWellFormedUtf16(text);
            }

            if (scalar.TryGetValue<char>(out var character) && char.IsSurrogate(character))
            {
                return false; // A lone surrogate is written as U+FFFD, a different text.
            }

            CopyWireNode(scalar).AsValue().TryGetValue(out text);
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            text = null;
            return false;
        }
    }

    // Never DeepClone a caller's customized JsonValue: cloning also runs its converter. Keep the common parsed
    // scalar and CLR string paths cheap; normalize anything else with the same options that measured it.
    public static JsonNode CopyWireNode(JsonNode node)
    {
        if (node is JsonValue scalar)
        {
            if (scalar.TryGetValue<JsonElement>(out var element))
            {
                return JsonValue.Create(element.Clone())!;
            }

            if (scalar.TryGetValue<string>(out var text))
            {
                return JsonValue.Create(text);
            }
        }

        return JsonNode.Parse(node.ToJsonString(WireOptions))!;
    }

    private static WriteFailure? Check(JsonObject resource)
    {
        // First write the entry as it would be published, into a sink that keeps nothing. The writer measures the real
        // UTF-8 bytes, escapes included; it refuses the first container past the depth limit and the sink refuses to grow
        // past the size limit; and parsed input it has not yet materialized is written as parsed, without expanding it.
        if (Write(resource, FhirTargetWriter.MaxJsonContainers - FhirTargetWriter.TopLevelEnclosingContainers) is { } failure)
        {
            return failure;
        }

        // Within both limits, check what the writer cannot see: it writes a CLR lone surrogate as U+FFFD, a different
        // value, and a malformed property name of a materialized object is only found when the object is enumerated.
        Stack<JsonNode> pending = new([resource]);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case JsonValue scalar when !Faithful(scalar):
                    return WriteFailure.SuppliedUnreadable;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        if (item is not null)
                        {
                            pending.Push(item);
                        }
                    }

                    break;
                case JsonObject obj:
                    try
                    {
                        foreach (var (_, value) in obj)
                        {
                            if (value is not null)
                            {
                                pending.Push(value);
                            }
                        }
                    }
                    catch (ArgumentException)
                    {
                        // Duplicate names: the object cannot be enumerated, and the writer has already read it as parsed.
                    }
                    catch (InvalidOperationException)
                    {
                        return WriteFailure.SuppliedUnreadable; // A property name that is not well-formed UTF-16.
                    }

                    break;
            }
        }

        return null;
    }

    private static bool Faithful(JsonValue scalar)
    {
        if (scalar.TryGetValue<JsonElement>(out var element))
        {
            try
            {
                _ = element.ValueKind == JsonValueKind.String ? element.GetString() : null; // Refuses an escaped lone surrogate.
                return element.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        if (scalar.TryGetValue<string>(out var text))
        {
            return PrimitiveText.IsWellFormedUtf16(text);
        }

        return !(scalar.TryGetValue<char>(out var character) && char.IsSurrogate(character));
    }

    // Writes the value with System.Text.Json's default writer (non-ASCII and HTML-sensitive characters escaped), at most
    // maxDepth containers deep, into a sink that keeps nothing and stops at the size limit. Anything else the writer or
    // serializer refuses (an escaped lone surrogate, a non-finite or unsupported CLR value) has no faithful wire form.
    private static WriteFailure? Write(JsonNode node, int maxDepth)
    {
        var sink = new BoundedSink(MaxSuppliedJsonBytes);
        using var writer = new Utf8JsonWriter(sink, new JsonWriterOptions { MaxDepth = maxDepth });
        try
        {
            node.WriteTo(writer, WireOptions);
            writer.Flush();
            return sink.Written > MaxSuppliedJsonBytes ? WriteFailure.SuppliedTooLarge : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return sink.Exceeded ? WriteFailure.SuppliedTooLarge
                : writer.CurrentDepth >= maxDepth ? WriteFailure.SuppliedTooDeep
                : WriteFailure.SuppliedUnreadable;
        }
    }

    // An output that discards what is written and refuses to grow past its limit. It refuses when the writer asks for more
    // room, never when it commits, so disposing the writer cannot throw. A requested span is at most six times the text
    // it encodes (escaping), so a request whose minimal size no longer fits is refused before it is allocated.
    private sealed class BoundedSink(long limit) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[4096];

        public long Written { get; private set; }

        public bool Exceeded { get; private set; }

        public void Advance(int count) => Written += count;

        public Memory<byte> GetMemory(int sizeHint = 0) => GetBuffer(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => GetBuffer(sizeHint);

        private byte[] GetBuffer(int sizeHint)
        {
            if (Written + (sizeHint / 6) > limit)
            {
                Exceeded = true;
                throw new InvalidOperationException("The supplied JSON exceeds its size limit.");
            }

            if (sizeHint > _buffer.Length)
            {
                _buffer = new byte[sizeHint];
            }

            return _buffer;
        }
    }
}
