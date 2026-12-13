// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>The validation resource limit that prevented a complete result.</summary>
public enum TemplateValidationLimitReason
{
    /// <summary>The issue is not a validation resource-limit marker.</summary>
    None = 0,

    /// <summary>The per-composition or shared work budget was exhausted.</summary>
    WorkBudgetExceeded = 1,

    /// <summary>The diagnostic text budget was exhausted.</summary>
    DiagnosticBudgetExceeded = 2,
}
