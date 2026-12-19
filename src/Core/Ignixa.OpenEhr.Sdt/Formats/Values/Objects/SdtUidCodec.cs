// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// The <c>UID_BASED_ID</c> of <c>_uid</c> and of an instruction reference's <c>composition_uid</c> (design section 4):
/// a bare string whose class its text decides, <c>OBJECT_VERSION_ID</c> for exactly three <c>::</c>-separated parts and
/// <c>HIER_OBJECT_ID</c> otherwise. The text is kept as written; whether it is a valid identifier is left to RM
/// validation. An identifier whose class differs from what its text would select needs a fragment.
/// </summary>
internal static class SdtUidCodec
{
    private const string Separator = "::";

    private static readonly SdtValueShape Shape = new([SdtValueShape.Bare], []);
    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "value");

    public static object Read(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(Shape);
        return Uid(SdtScalars.String(input, SdtValueShape.Bare, scope) ?? throw input.Missing(), scope);
    }

    public static bool Write(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (Text(value, writer) is not { } text)
        {
            return false;
        }

        writer.String(at, null, text);
        return true;
    }

    /// <summary>Returns the identifier <paramref name="text"/> selects, with the text kept as written.</summary>
    public static UidBasedId Uid(string text, SdtValueScope scope)
    {
        scope.Ledger.ChargeWork(1 + Fields.SdtLedger.ScanUnits(text.Length));
        return IsVersion(text) ? new ObjectVersionId { Value = text } : new HierObjectId { Value = text };
    }

    /// <summary>
    /// Returns the text of an identifier that reading it would restore: exactly a hierarchical or version id with only
    /// its value, of the class its text selects; otherwise <see langword="null"/>.
    /// </summary>
    public static string? Text(object value, SdtValueWriter writer)
    {
        if (value is not UidBasedId { Value: { } text } || !writer.OnlyHandled(value, Members))
        {
            return null;
        }

        writer.Scope.Ledger.ChargeWork(1 + Fields.SdtLedger.ScanUnits(text.Length));
        Type selected = IsVersion(text) ? typeof(ObjectVersionId) : typeof(HierObjectId);
        return value.GetType() == selected ? text : null;
    }

    private static bool IsVersion(string text)
    {
        int first = text.IndexOf(Separator, StringComparison.Ordinal);
        if (first < 0)
        {
            return false;
        }

        int second = text.IndexOf(Separator, first + Separator.Length, StringComparison.Ordinal);
        return second >= 0 && text.IndexOf(Separator, second + Separator.Length, StringComparison.Ordinal) < 0;
    }
}
