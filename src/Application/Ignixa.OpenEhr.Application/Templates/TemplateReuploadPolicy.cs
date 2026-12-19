// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// What an upload of a template id the tenant already has does (<see cref="TemplateUploadOptions.Reupload"/>).
/// Whatever the policy, an upload of a taken id never answers 501, and never replaces a template a stored composition uses
/// or the tenant's FHIR Connect bootstrap depends on.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1008:Enums should have zero value",
    Justification = "A configured policy is always one of the named ones: an unset (0) value must not silently mean either, so the option's setter refuses it.")]
public enum TemplateReuploadPolicy
{
    /// <summary>Every upload of a taken template id is refused (409), whatever its text: the v0.1 behaviour.</summary>
    Reject = 1,

    /// <summary>
    /// An upload of the stored text again succeeds and changes nothing (the stored template's metadata is returned); one
    /// of different text replaces the template while no stored composition uses it and the tenant's FHIR Connect bootstrap
    /// does not depend on it, and is refused (409) otherwise, or when the storage cannot replace templates.
    /// </summary>
    ReplaceUnreferenced = 2,
}
