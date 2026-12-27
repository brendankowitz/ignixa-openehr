// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// Typed canonical fragments (<c>|raw</c>, design section 6) at a resolved RM object slot. A fragment is an object with
/// exactly one string <c>_type</c> at its top level that conforms to the slot's logical type; it is read with
/// <see cref="OpenEhrJson"/> as the slot's storage closure once its size and nesting are bounded and every RM object it
/// can decode (one per JSON object) is charged as a node, and a widened storage
/// closure is checked against the logical type member by member. Errors are fixed issues: an
/// <see cref="OpenEhrJsonException"/>'s message and JSON path, which may quote the input, are never surfaced.
/// </summary>
internal static class SdtRawFragment
{
    private const string TypeProperty = "_type";

    /// <summary>
    /// The canonical serializer's nesting ceiling (<c>RmJson.MaxDepth</c>), which counts the levels that enclose a
    /// fragment once it is part of a composition.
    /// </summary>
    private const int SerializerCeiling = SdtFormatOptions.MaxNestingCeiling;

    /// <summary>
    /// Reads the fragment of <paramref name="input"/> for <paramref name="slot"/>: <c>wrong-type</c> for a top-level
    /// <c>_type</c> that does not conform to the slot; <c>invalid-raw</c> for a primitive slot, a missing, repeated or
    /// non-string <c>_type</c>, or content the serializer refuses or whose bounds do not have the slot's logical type
    /// (nested content is the fragment's, so it is invalid rather than of the wrong type); <c>depth-limit</c> when the
    /// fragment and the levels enclosing the slot exceed the serializer's ceiling; <c>node-limit</c> or <c>work-limit</c>
    /// when its objects and values do not fit the budget, before any of it is decoded.
    /// </summary>
    public static object Read(SdtValueInput input, SdtStagedField field, SdtValueSlot slot, SdtValueScope scope)
    {
        JsonElement fragment = field.Value;
        if (slot.FragmentType is not { } expected || slot.Storage is not { } storage)
        {
            throw SdtRefusals.Raw(field.Ordinal, input.Path);
        }

        string type = TopLevelType(fragment, input, field, scope) ?? throw SdtRefusals.Raw(field.Ordinal, input.Path);
        if (!expected.TryResolveValueType(type, out _))
        {
            throw input.WrongType(field.Ordinal);
        }

        Admit(fragment, input.Depth, field.Ordinal, scope);
        int length = JsonMarshal.GetRawUtf8Value(fragment).Length;
        scope.Ledger.ChargeText(length, field.Ordinal);
        scope.Ledger.ChargeWork(SdtLedger.ScanUnits(length), field.Ordinal);

        // The canonical decoder is opaque: it is polled immediately before it starts and as soon as it returns. A refusal
        // it causes is raised by the caller's handler, which observes cancellation first.
        scope.Ledger.Poll();
        object value;
        try
        {
            value = OpenEhrJson.Deserialize(fragment.GetRawText(), StaticType(expected, storage).RmName);
        }
        catch (OpenEhrJsonException)
        {
            // The exception's message and path may quote the fragment; only the fixed issue is reported.
            throw SdtRefusals.Raw(field.Ordinal, input.Path);
        }

        scope.Ledger.Poll();

        // The one decode was prepaid by Admit; its typed members are walked, each charged, before anything routes or
        // compares them, so every identifier the fragment holds is bounded as a field's would be (value-limit).
        SdtRmGraph.Check(value, scope.Ledger, SerializerCeiling, field.Ordinal);
        return SdtLogicalTypes.Conforms(value, expected, scope.Ledger) ? value : throw SdtRefusals.Raw(field.Ordinal, input.Path);
    }

    /// <summary>
    /// Writes <paramref name="value"/> as a canonical fragment at the writer's current depth, which counts toward the
    /// serializer's ceiling; a value with no canonical form (an unregistered type, a non-conforming member, a non-finite
    /// real, an unpaired surrogate, too deep) is refused <c>unrepresentable</c> at <paramref name="path"/>.
    /// </summary>
    public static void Write(Utf8JsonWriter writer, object value, string path)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out _))
        {
            throw Unrepresentable(path);
        }

        try
        {
            OpenEhrJson.Serialize(writer, value);
        }
        catch (OpenEhrJsonException)
        {
            throw Unrepresentable(path);
        }
    }

    /// <summary>
    /// The registered type the serializer reads as: the expected type (the serializer then checks everything), unless the
    /// storage is a wider closure of the same generic class, which is read instead and checked against the logical type
    /// afterwards. A merged leaf expects its common text type.
    /// </summary>
    private static RmTypeInfo StaticType(RmTypeInfo expected, RmTypeInfo storage) =>
        expected.RmGenericName == storage.RmGenericName && !storage.ClrType.IsAssignableFrom(expected.ClrType) ? storage : expected;

    /// <summary>Returns the fragment's single string <c>_type</c>, or <see langword="null"/> when it is missing, repeated or not a string.</summary>
    private static string? TopLevelType(JsonElement fragment, SdtValueInput input, SdtStagedField field, SdtValueScope scope)
    {
        scope.Ledger.ChargeWork(fragment.GetPropertyCount(), field.Ordinal);
        JsonElement? type = null;
        foreach (JsonProperty property in fragment.EnumerateObject())
        {
            if (property.NameEquals(TypeProperty))
            {
                if (type is not null || property.Value.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                type = property.Value;
            }
        }

        return type is { } name ? SdtScalars.Identifier(field with { Value = name }, input, scope) : null;
    }

    /// <summary>
    /// Walks the fragment once, before anything of it is decoded or copied: one work unit per JSON value, one node
    /// (<see cref="SdtFormatOptions.MaxNodes"/>) per JSON object, and <c>depth-limit</c> for nesting that the enclosing
    /// containers and the fragment together take past the serializer's ceiling. The canonical reader allocates one RM
    /// object per JSON object at most (the root included; the caller charges no node of its own for a fragment), so the
    /// node count is an upper bound on what decoding allocates. A container is charged before it is queued, so a refusal
    /// ends the walk having held no more entries than were paid for.
    /// </summary>
    private static void Admit(JsonElement fragment, int enclosing, int ordinal, SdtValueScope scope)
    {
        int allowance = SerializerCeiling - enclosing;
        var pending = new Stack<(JsonElement Value, int Depth)>();
        Visit(fragment, 1, allowance, pending, scope.Ledger, ordinal);
        while (pending.TryPop(out (JsonElement Value, int Depth) current))
        {
            if (current.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in current.Value.EnumerateObject())
                {
                    Visit(property.Value, current.Depth + 1, allowance, pending, scope.Ledger, ordinal);
                }
            }
            else
            {
                foreach (JsonElement item in current.Value.EnumerateArray())
                {
                    Visit(item, current.Depth + 1, allowance, pending, scope.Ledger, ordinal);
                }
            }
        }
    }

    /// <summary>Charges one JSON value of a fragment at container depth <paramref name="depth"/> and queues it when it is a container.</summary>
    private static void Visit(JsonElement value, int depth, int allowance, Stack<(JsonElement Value, int Depth)> pending, SdtLedger ledger, int ordinal)
    {
        ledger.ChargeWork(1, ordinal);
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            return;
        }

        if (depth > allowance)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal);
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            ledger.ChargeNode(ordinal);
        }

        pending.Push((value, depth));
    }

    private static SdtRefusalException Unrepresentable(string path) =>
        SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null, path);
}
