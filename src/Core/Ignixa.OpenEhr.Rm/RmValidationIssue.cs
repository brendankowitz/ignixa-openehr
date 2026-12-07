// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>One violated rule found by <see cref="RmValidator"/>.</summary>
/// <param name="Path">Instance path of the offending attribute; see <see cref="RmValidator.CheckMandatory"/> for the format.</param>
/// <param name="RmTypeName">RM name of the object that owns the attribute, e.g. <c>COMPOSITION</c>.</param>
/// <param name="AttributeName">
/// RM attribute name, e.g. <c>language</c>; empty for an invariant of a whole object, which is reported at the object's path.
/// </param>
/// <param name="Message">Human-readable description of the violation. It never contains the offending value.</param>
public sealed record RmValidationIssue(string Path, string RmTypeName, string AttributeName, string Message)
{
    /// <summary>
    /// Gets the stable id of the violated rule, one of the <see cref="RmValidationRules"/> constants, so callers can tell
    /// issue kinds apart without parsing <see cref="Message"/>. Defaults to <see cref="RmValidationRules.Mandatory"/>.
    /// It is not a positional member (construction and deconstruction take the four above), but it takes part in equality:
    /// two issues that differ only in <see cref="Rule"/> are not equal.
    /// </summary>
    public string Rule { get; init; } = RmValidationRules.Mandatory;
}
