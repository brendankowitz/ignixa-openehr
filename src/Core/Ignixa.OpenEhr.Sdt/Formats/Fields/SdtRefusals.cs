// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>Builds the refusals of the FLAT and STRUCTURED formats: fixed codes and messages, never input text.</summary>
internal static class SdtRefusals
{
    /// <summary>A refusal with <paramref name="code"/> and its fixed <paramref name="message"/>.</summary>
    public static SdtRefusalException Refuse(string code, string message, int? ordinal, string path = SdtIssueCodes.RootPath, SdtIssueKind? kind = null, SdtSpan? span = null) =>
        new(new SdtIssue(path, code, message, SdtIssueSeverity.Error, kind, span, ordinal));

    /// <summary>A JSON value or container of a kind the shape does not allow at its place (<c>invalid-shape</c>).</summary>
    public static SdtRefusalException Shape(int? ordinal) => Refuse(SdtIssueCodes.InvalidShape, SdtIssueCodes.InvalidShapeMessage, ordinal);

    /// <summary>A <c>|raw</c> value that is not a canonical object, or a fragment where none is allowed (<c>invalid-raw</c>).</summary>
    public static SdtRefusalException Raw(int? ordinal, string path = SdtIssueCodes.RootPath, SdtSpan? span = null) =>
        Refuse(SdtIssueCodes.InvalidRaw, SdtIssueCodes.InvalidRawMessage, ordinal, path, span is null ? null : SdtIssueKind.Suffix, span);

    /// <summary>Re-issues a key parser refusal at property visit <paramref name="ordinal"/>.</summary>
    public static SdtRefusalException AtField(SdtIssue issue, int ordinal) =>
        new(new SdtIssue(issue.Path, issue.Code, issue.Message, issue.Severity, issue.Kind, issue.Span, ordinal));
}
