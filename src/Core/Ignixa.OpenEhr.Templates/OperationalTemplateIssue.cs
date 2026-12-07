// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A non-fatal finding about an OPT that parsed: the template is usable but the parsed model is not a
/// complete image of the XML. Fatal problems are thrown as <see cref="OperationalTemplateParseException"/>.
/// </summary>
/// <param name="Severity">The severity.</param>
/// <param name="Code">A stable identifier for the kind of issue, such as <c>unaddressable-children</c>.</param>
/// <param name="Message">A human-readable description naming what was affected.</param>
/// <param name="LineNumber">The 1-based line of the XML node the issue concerns.</param>
/// <param name="LinePosition">The 1-based position on <paramref name="LineNumber"/>.</param>
/// <param name="NodeId">
/// The at-code of the constraint object the issue concerns (for <c>unaddressable-children</c>, the dropped
/// object, and the message names the object that contained it; for <c>unapplied-template-constraint</c>, the
/// template override's <c>node_id</c>), or <see langword="null"/> when it has none.
/// </param>
public sealed record OperationalTemplateIssue(
    OperationalTemplateIssueSeverity Severity,
    string Code,
    string Message,
    int LineNumber,
    int LinePosition,
    string? NodeId)
{
    /// <summary>Identifies a template constraint override that was not applied to the definition.</summary>
    public const string UnappliedTemplateConstraintCode = "unapplied-template-constraint";
}
