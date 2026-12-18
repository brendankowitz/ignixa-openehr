// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values.Objects;

/// <summary>
/// <c>INSTRUCTION_DETAILS</c> of <c>_instruction_details</c> (Simplified Formats 5.14): <c>|composition_uid</c>,
/// <c>|path</c> and <c>|activity_id</c>, all required, into an <c>instruction_id</c> of type <c>INSTRUCTION</c> in
/// namespace <c>local</c> whose id class its text decides (see <see cref="SdtUidCodec"/>). The path must be an
/// archetype path; a malformed one is <c>invalid-path</c> positioned in the path's own text, never repeating it. The
/// activity id is kept as written. Workflow details, another reference type or namespace need a fragment.
/// </summary>
internal static class SdtInstructionDetailsCodec
{
    private const string Local = "local";
    private const string InstructionType = "INSTRUCTION";
    private const string CompositionUid = "|composition_uid";
    private const string Path = "|path";
    private const string ActivityId = "|activity_id";

    private static readonly SdtValueShape Shape = new([CompositionUid, Path, ActivityId], []);
    private static readonly FrozenSet<string> Members = FrozenSet.Create(StringComparer.Ordinal, "instruction_id", "activity_id");
    private static readonly FrozenSet<string> ReferenceMembers = FrozenSet.Create(StringComparer.Ordinal, "namespace", "type", "id", "path");

    public static object Read(SdtValueInput input, SdtValueScope scope)
    {
        input.Expect(Shape);
        string uid = SdtScalars.String(input, CompositionUid, scope) ?? throw input.Missing();
        string path = PathText(input, scope);
        return new InstructionDetails
        {
            InstructionId = new LocatableRef { Namespace = Local, Type = InstructionType, Id = SdtUidCodec.Uid(uid, scope), Path = path },
            ActivityId = SdtScalars.String(input, ActivityId, scope) ?? throw input.Missing(),
        };
    }

    public static bool Write(object value, SdtValueWriter writer, ImmutableArray<SdtValueStep> at)
    {
        if (value.GetType() != typeof(InstructionDetails) || !writer.OnlyHandled(value, Members))
        {
            return false;
        }

        var details = (InstructionDetails)value;
        if (details is not { ActivityId: { } activity, InstructionId: { Namespace: Local, Type: InstructionType, Path: { } path, Id: { } id } reference }
            || reference.GetType() != typeof(LocatableRef)
            || !writer.OnlyHandled(reference, ReferenceMembers)
            || SdtUidCodec.Text(id, writer) is not { } uid
            || !IsPath(path, writer.Scope))
        {
            return false;
        }

        writer.String(at, "composition_uid", uid);
        writer.String(at, "path", path);
        writer.String(at, "activity_id", activity);
        return true;
    }

    /// <summary>Returns the path, checked with the archetype path parser; its issue is translated by kind and span only.</summary>
    private static string PathText(SdtValueInput input, SdtValueScope scope)
    {
        if (input.Field(Path) is not { } field)
        {
            throw input.Missing();
        }

        string text = SdtScalars.String(field, input, scope);
        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(text.Length), field.Ordinal);
        ArchetypePathParseResult parsed = ArchetypePath.Parse(text);
        if (parsed.IsSuccess)
        {
            return text;
        }

        ArchetypePathSpan span = parsed.Issues[0].Span;
        throw SdtRefusals.Refuse(SdtIssueCodes.InvalidPath, SdtIssueCodes.InvalidPathMessage, field.Ordinal, input.Path, SdtIssueKind.Path, new SdtSpan(span.Start, span.Length));
    }

    private static bool IsPath(string path, SdtValueScope scope)
    {
        scope.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(path.Length));
        return ArchetypePath.Parse(path).IsSuccess;
    }
}
