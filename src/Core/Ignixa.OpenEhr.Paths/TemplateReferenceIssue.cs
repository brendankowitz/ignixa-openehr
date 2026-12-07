// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// An ARCHETYPE_INTERNAL_REF that could not be followed. <see cref="Reference"/> is the innermost reference
/// that failed, which is not the one at the descent step when the failure is in a reference its target
/// path passes through.
/// </summary>
internal sealed record TemplateReferenceIssue(TemplateReferenceIssueKind Kind, ArchetypeInternalRef Reference, string Message);
