// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Whether the storage can replace and delete templates safely: the template store implements
/// <see cref="ITemplateLifecycle"/> and the unit of work declares <see cref="IEnforcesTemplateRevisions"/>, so a commit
/// validated against a template's old text cannot be stored after the template changed. Found by type checks on the
/// injected instances, as <see cref="ListTemplatesHandler"/> finds its port: a decorator keeps the capability only when it
/// implements both itself.
/// </summary>
internal static class TemplateLifecycleCapability
{
    /// <summary>The message of the <see cref="OpenEhrProblem.NotSupported"/> of a replacement or deletion without the capability.</summary>
    public const string NotSupported = "This server's storage cannot replace or delete templates.";

    /// <summary>Returns the lifecycle port of <paramref name="templates"/>, or null when the storage lacks the capability.</summary>
    public static ITemplateLifecycle? Find(ITemplateStore templates, IOpenEhrUnitOfWork unitOfWork) =>
        unitOfWork is IEnforcesTemplateRevisions ? templates as ITemplateLifecycle : null;
}
