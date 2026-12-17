// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Configuration of the template upload (<see cref="UploadTemplateHandler"/>). The module registers one instance unless the
/// host registered its own; the host does not bind it from configuration yet (the Web owner binds it later), so until then
/// it keeps its default.
/// </summary>
public sealed class TemplateUploadOptions
{
    /// <summary>
    /// Gets or sets what an upload (<c>POST /definition/template/adl1.4</c>) of a template id the tenant already has does.
    /// Default <see cref="TemplateReuploadPolicy.ReplaceUnreferenced"/>: the stored text uploaded again succeeds and changes
    /// nothing, and different text replaces the template while no stored composition uses it and the tenant's FHIR Connect
    /// bootstrap does not depend on it, when the storage can replace
    /// templates (the template store implements <see cref="Domain.ITemplateLifecycle"/> and the unit of work declares
    /// <see cref="Domain.IEnforcesTemplateRevisions"/>); otherwise the upload is <see cref="OpenEhrProblem.AlreadyExists"/>.
    /// <see cref="TemplateReuploadPolicy.Reject"/> refuses every upload of a taken id.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is not a named policy.</exception>
    public TemplateReuploadPolicy Reupload
    {
        get;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The template re-upload policy is not a named policy.");
            }

            field = value;
        }
    } = TemplateReuploadPolicy.ReplaceUnreferenced;
}
