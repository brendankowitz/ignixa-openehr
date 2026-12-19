// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A finding of a FLAT or STRUCTURED operation: the reason it was refused (<see cref="SdtIssueSeverity.Error"/>) or a
/// warning about an inferred or unused value. Nothing in an issue repeats input text: no keys, values or names.
/// </summary>
/// <param name="Path">
/// <c>/</c>, or a path of registered RM attribute names and zero-based ordinals, clipped to <see cref="MaxPathLength"/>
/// UTF-16 code units: a longer path ends with <c>...</c>.
/// </param>
/// <param name="Code">A stable identifier for the kind of issue, such as <c>invalid-segment</c>.</param>
/// <param name="Message">A fixed description for <see cref="Code"/>.</param>
/// <param name="Severity">Whether the issue refused the operation.</param>
/// <param name="Kind">The part of a positioned string the issue is about, when it has one.</param>
/// <param name="Span">Where in that string, in UTF-16 code units of the decoded text.</param>
/// <param name="FieldOrdinal">The zero-based number of the property visit that the issue is about.</param>
/// <exception cref="ArgumentNullException">A string argument is <see langword="null"/>.</exception>
/// <exception cref="ArgumentOutOfRangeException">An enumeration value is undefined, or the ordinal is negative.</exception>
public sealed record SdtIssue(
    string Path,
    string Code,
    string Message,
    SdtIssueSeverity Severity,
    SdtIssueKind? Kind = null,
    SdtSpan? Span = null,
    int? FieldOrdinal = null)
{
    /// <summary>The longest <see cref="Path"/>, in UTF-16 code units, including a trailing <c>...</c>.</summary>
    public const int MaxPathLength = WebTemplateIssue.MaxPathLength;

    /// <summary>Gets <c>/</c> or a path of registered attribute names and ordinals, clipped to <see cref="MaxPathLength"/>.</summary>
    public string Path { get; } = WebTemplateDiagnostics.ClipPath(Path ?? throw new ArgumentNullException(nameof(Path)));

    /// <summary>Gets a stable identifier for the kind of issue.</summary>
    public string Code { get; } = Code ?? throw new ArgumentNullException(nameof(Code));

    /// <summary>Gets the fixed description for <see cref="Code"/>.</summary>
    public string Message { get; } = Message ?? throw new ArgumentNullException(nameof(Message));

    /// <summary>Gets whether the issue refused the operation.</summary>
    public SdtIssueSeverity Severity { get; } = Enum.IsDefined(Severity) ? Severity : throw new ArgumentOutOfRangeException(nameof(Severity));

    /// <summary>Gets the part of a positioned string the issue is about, when it has one.</summary>
    public SdtIssueKind? Kind { get; } = Kind is not { } kind || Enum.IsDefined(kind) ? Kind : throw new ArgumentOutOfRangeException(nameof(Kind));

    /// <summary>Gets the zero-based number of the property visit that the issue is about.</summary>
    public int? FieldOrdinal { get; } = FieldOrdinal is not < 0 ? FieldOrdinal : throw new ArgumentOutOfRangeException(nameof(FieldOrdinal));
}
