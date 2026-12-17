// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>What <see cref="ITemplateLifecycle.ProvisionAsync"/> did with one template.</summary>
[SuppressMessage(
    "Design",
    "CA1008:Enums should have zero value",
    Justification = "Every outcome is one of the named ones: an unset (0) value must not silently mean any of them, so TemplateProvisionResult refuses it.")]
public enum TemplateProvisionOutcome
{
    /// <summary>The tenant had no template with the id: it was stored and reserved for the owner.</summary>
    Added = 1,

    /// <summary>The tenant had the template with the same revision: it was reserved for the owner, its stored record kept.</summary>
    Existing = 2,

    /// <summary>The tenant had the template with another revision: neither it nor the owner's set changed for it.</summary>
    Differs = 3,
}
