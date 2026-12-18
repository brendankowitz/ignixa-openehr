// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// Collects the fields the descriptors emit for one value, in descriptor order. A part the field form cannot carry
/// (a string that is not valid UTF-16, a non-finite real, a surrogate Character) marks the value being written as
/// failed, so the descriptor falls back to a fragment; a sub-value that its descriptor cannot write becomes a typed
/// fragment at its own sub-path, the smallest addressable one. Call-local and not thread-safe.
/// </summary>
internal sealed class SdtValueWriter(SdtValueScope scope)
{
    private const string RawSuffix = "raw";

    private readonly ImmutableArray<SdtValueField>.Builder _fields = ImmutableArray.CreateBuilder<SdtValueField>();
    private int _failures;

    // The RM type of the innermost value being written through Value, and its sub-path: a bare field there is its bare form.
    private string? _valueType;
    private ImmutableArray<SdtValueStep> _valueAt;

    public SdtValueScope Scope { get; } = scope;

    /// <summary>Gets the fields emitted so far.</summary>
    public ImmutableArray<SdtValueField> Fields => _fields.ToImmutable();

    /// <summary>Returns the position to rewind to if the value about to be written cannot be carried.</summary>
    public (int Fields, int Failures) Mark() => (_fields.Count, _failures);

    /// <summary>True when no part written since <paramref name="mark"/> failed.</summary>
    public bool SucceededSince((int Fields, int Failures) mark) => _failures == mark.Failures;

    /// <summary>Discards everything written since <paramref name="mark"/>, failures included.</summary>
    public void Rewind((int Fields, int Failures) mark)
    {
        _fields.Count = mark.Fields;
        _failures = mark.Failures;
    }

    /// <summary>Marks the value being written as one the fields cannot carry.</summary>
    public void Fail() => _failures++;

    /// <summary>
    /// True when every populated registered member of <paramref name="value"/> (non-null, a non-empty list, any value-typed
    /// member) is one of <paramref name="handled"/>, and the value's CLR type is registered: nothing it holds goes unaccounted.
    /// </summary>
    public bool OnlyHandled(object value, FrozenSet<string> handled)
    {
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? info))
        {
            return false;
        }

        Scope.Ledger.ChargeWork(1 + info.Attributes.Count);
        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            if (!handled.Contains(attribute.Name) && IsPopulated(attribute.Get(value)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Emits a string part; nothing when <paramref name="text"/> is <see langword="null"/>.</summary>
    public void String(ImmutableArray<SdtValueStep> at, string? suffix, string? text)
    {
        if (text is null)
        {
            return;
        }

        Scope.Ledger.ChargeText(text.Length);
        if (!IsWellFormed(text))
        {
            _failures++;
            return;
        }

        Add(at, suffix, SdtValueToken.String(text));
    }

    /// <summary>Emits a boolean part; nothing when <paramref name="value"/> is <see langword="null"/>.</summary>
    public void Boolean(ImmutableArray<SdtValueStep> at, string? suffix, bool? value)
    {
        if (value is { } flag)
        {
            Add(at, suffix, SdtValueToken.Bool(flag));
        }
    }

    /// <summary>Emits an integer part; nothing when <paramref name="value"/> is <see langword="null"/>.</summary>
    public void Integer(ImmutableArray<SdtValueStep> at, string? suffix, long? value)
    {
        if (value is { } number)
        {
            Add(at, suffix, SdtValueToken.Integral(number));
        }
    }

    /// <summary>Emits a real part; nothing when <paramref name="value"/> is <see langword="null"/>; a non-finite real cannot be carried.</summary>
    public void Real(ImmutableArray<SdtValueStep> at, string? suffix, double? value)
    {
        if (value is not { } number)
        {
            return;
        }

        if (!double.IsFinite(number))
        {
            _failures++;
            return;
        }

        Add(at, suffix, SdtValueToken.Number(number));
    }

    /// <summary>Emits one RM Character as a one-unit string; a surrogate cannot be carried.</summary>
    public void Character(ImmutableArray<SdtValueStep> at, string suffix, char value)
    {
        if (char.IsSurrogate(value))
        {
            _failures++;
            return;
        }

        String(at, suffix, value.ToString());
    }

    /// <summary>Emits octets as canonical base64, charged before the text is built; nothing for <see langword="null"/>.</summary>
    public void Base64(ImmutableArray<SdtValueStep> at, string suffix, byte[]? octets)
    {
        if (octets is null)
        {
            return;
        }

        Scope.Ledger.ChargeText((octets.Length + 2L) / 3 * 4);
        Add(at, suffix, SdtValueToken.String(Convert.ToBase64String(octets)));
    }

    /// <summary>
    /// Writes <paramref name="value"/> (nothing when <see langword="null"/>) at sub-path <paramref name="at"/> with its own
    /// descriptor, or, when that descriptor cannot carry it, as a typed fragment there.
    /// </summary>
    public void Value(ImmutableArray<SdtValueStep> at, object? value, SdtValueSlot slot)
    {
        if (value is null)
        {
            return;
        }

        if (at.Length > Scope.Options.MaxDepth)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal: null);
        }

        string? enclosingType = _valueType;
        ImmutableArray<SdtValueStep> enclosingAt = _valueAt;
        (_valueType, _valueAt) = (slot.Descriptor, at);
        if (!SdtValueCodec.TryWrite(value, slot, this, at))
        {
            Fragment(at, value, slot);
        }

        (_valueType, _valueAt) = (enclosingType, enclosingAt);
    }

    /// <summary>
    /// Emits <paramref name="value"/> as a typed fragment at <paramref name="at"/>, if a fragment there would read back:
    /// its type must conform to the slot's (a mismatch fails the enclosing value).
    /// </summary>
    public void Fragment(ImmutableArray<SdtValueStep> at, object value, SdtValueSlot slot)
    {
        if (slot.FragmentType is not { } type || !SdtLogicalTypes.Conforms(value, type, Scope.Ledger))
        {
            _failures++;
            return;
        }

        Add(at, RawSuffix, SdtValueToken.Raw(value));
    }

    private static bool IsPopulated(object? member) => member switch
    {
        null => false,
        byte[] => true,
        ICollection collection => collection.Count > 0,
        _ => true,
    };

    /// <summary>True when every surrogate in <paramref name="text"/> is part of a pair, so it has a UTF-8 form.</summary>
    private static bool IsWellFormed(string text)
    {
        for (int position = 0; position < text.Length; position++)
        {
            if (char.IsHighSurrogate(text[position]) && position + 1 < text.Length && char.IsLowSurrogate(text[position + 1]))
            {
                position++;
            }
            else if (char.IsSurrogate(text[position]))
            {
                return false;
            }
        }

        return true;
    }

    private void Add(ImmutableArray<SdtValueStep> at, string? suffix, SdtValueToken token)
    {
        Scope.Ledger.ChargeWork(1);
        _fields.Add(new SdtValueField(at, suffix, token, suffix is null && at == _valueAt ? _valueType : null));
    }
}
