// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The stable issue codes of the FLAT and STRUCTURED formats and their fixed messages. A message never carries input
/// text and is never interpolated; every limit shares <see cref="LimitMessage"/>.
/// </summary>
internal static class SdtIssueCodes
{
    public const string InvalidCharacter = "invalid-character";
    public const string InvalidSegment = "invalid-segment";
    public const string InvalidIndex = "invalid-index";
    public const string InvalidSuffix = "invalid-suffix";
    public const string InvalidPath = "invalid-path";
    public const string InvalidShape = "invalid-shape";
    public const string InvalidValue = "invalid-value";
    public const string InvalidRaw = "invalid-raw";
    public const string UnknownRoot = "unknown-root";
    public const string UnknownKey = "unknown-key";
    public const string UnknownSuffix = "unknown-suffix";
    public const string UnknownContext = "unknown-context";
    public const string DuplicateField = "duplicate-field";
    public const string Conflict = "conflict";
    public const string AmbiguousRoute = "ambiguous-route";
    public const string Cardinality = "cardinality";
    public const string MissingRequired = "missing-required";
    public const string WrongType = "wrong-type";
    public const string TemplateMismatch = "template-mismatch";
    public const string UnsupportedTemplate = "unsupported-template";
    public const string UnresolvedTerm = "unresolved-term";
    public const string UnsupportedOffset = "unsupported-offset";
    public const string Unrepresentable = "unrepresentable";
    public const string Cycle = "cycle";

    public const string InputLimit = "input-limit";
    public const string KeyLimit = "key-limit";
    public const string KeyLengthLimit = "key-length-limit";
    public const string SegmentLimit = "segment-limit";
    public const string SuffixLimit = "suffix-limit";
    public const string IndexLimit = "index-limit";
    public const string ArrayLimit = "array-limit";
    public const string DepthLimit = "depth-limit";
    public const string ValueLimit = "value-limit";
    public const string NodeLimit = "node-limit";
    public const string TextLimit = "text-limit";
    public const string WorkLimit = "work-limit";
    public const string DiagnosticLimit = "diagnostic-limit";
    public const string OutputLimit = "output-limit";

    public const string ContextOverridden = "context-overridden";
    public const string ContextUnused = "context-unused";
    public const string AssumedReference = "assumed-reference";
    public const string AssumedTerminology = "assumed-terminology";
    public const string DefaultedTime = "defaulted-time";

    public const string InvalidCharacterMessage = "Invalid field character.";
    public const string InvalidSegmentMessage = "Expected a field segment.";
    public const string InvalidIndexMessage = "Invalid occurrence index.";
    public const string InvalidSuffixMessage = "Invalid field suffix.";
    public const string InvalidPathMessage = "Invalid archetype path.";
    public const string InvalidShapeMessage = "Invalid JSON shape.";
    public const string InvalidValueMessage = "Invalid field value.";
    public const string InvalidRawMessage = "Invalid canonical fragment.";
    public const string UnknownRootMessage = "Unknown composition root.";
    public const string UnknownKeyMessage = "Unknown field.";
    public const string UnknownSuffixMessage = "Unknown attribute suffix.";
    public const string UnknownContextMessage = "Unknown context field.";
    public const string DuplicateFieldMessage = "Field assigned twice.";
    public const string ConflictMessage = "Conflicting field assignments.";
    public const string AmbiguousRouteMessage = "Ambiguous template route.";
    public const string CardinalityMessage = "Invalid occurrence count.";
    public const string MissingRequiredMessage = "Required field missing.";
    public const string WrongTypeMessage = "Incompatible RM type.";
    public const string TemplateMismatchMessage = "Template identity mismatch.";
    public const string UnsupportedTemplateMessage = "Unsupported template route.";
    public const string UnresolvedTermMessage = "Term cannot be resolved.";
    public const string UnsupportedOffsetMessage = "Event offset cannot be applied.";
    public const string UnrepresentableMessage = "No lossless field representation.";
    public const string CycleMessage = "Cyclic RM graph.";
    public const string LimitMessage = "Format limit exceeded.";
    public const string ContextOverriddenMessage = "Explicit field overrides context.";
    public const string ContextUnusedMessage = "Context default has no target.";
    public const string AssumedReferenceMessage = "Reference type was inferred.";
    public const string AssumedTerminologyMessage = "Terminology was inferred.";
    public const string DefaultedTimeMessage = "Time was derived.";

    /// <summary>The path of an issue that has no RM location, such as a malformed key.</summary>
    public const string RootPath = "/";

    /// <summary>A refusal about a positioned part of one string, at <see cref="RootPath"/>.</summary>
    public static SdtIssue Refusal(string code, string message, SdtIssueKind kind, SdtSpan span) =>
        new(RootPath, code, message, SdtIssueSeverity.Error, kind, span);

    /// <summary>A <see cref="SdtIssueKind.Limit"/> refusal; every limit shares <see cref="LimitMessage"/>.</summary>
    public static SdtIssue LimitExceeded(string code, SdtSpan span) => Refusal(code, LimitMessage, SdtIssueKind.Limit, span);
}
