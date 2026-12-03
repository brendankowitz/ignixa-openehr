// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>One violated rule found by <see cref="RmValidator"/>.</summary>
/// <param name="Path">Instance path of the offending attribute; see <see cref="RmValidator.CheckMandatory"/> for the format.</param>
/// <param name="RmTypeName">RM name of the object that owns the attribute, e.g. <c>COMPOSITION</c>.</param>
/// <param name="AttributeName">RM attribute name, e.g. <c>language</c>.</param>
/// <param name="Message">Human-readable description of the violation.</param>
public sealed record RmValidationIssue(string Path, string RmTypeName, string AttributeName, string Message);
