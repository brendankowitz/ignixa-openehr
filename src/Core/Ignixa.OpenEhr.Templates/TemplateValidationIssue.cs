// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A rejected value or unverifiable constraint, identified by an instance path and a stable code.</summary>
public sealed record TemplateValidationIssue(string Path, string Code, string Message);
