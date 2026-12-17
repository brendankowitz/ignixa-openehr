// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>
/// The outcome of an <see cref="ITemplateLifecycle"/> operation: what was replaced or deleted, or why nothing was. The
/// failures are checked in the order template (<see cref="NotFound"/>), then references (<see cref="Referenced"/>).
/// </summary>
public abstract record TemplateChangeResult
{
    // Closed hierarchy: only the nested records derive from this type.
    private TemplateChangeResult()
    {
    }

    /// <summary>The template was replaced. <paramref name="Previous"/> is the template as stored before.</summary>
    public sealed record Replaced(TemplateRecord Previous) : TemplateChangeResult
    {
        /// <summary>Gets the template as stored before the replacement.</summary>
        public TemplateRecord Previous { get; } = Previous ?? throw new ArgumentNullException(nameof(Previous));
    }

    /// <summary>The template was deleted. <paramref name="Previous"/> is the template as stored before.</summary>
    public sealed record Deleted(TemplateRecord Previous) : TemplateChangeResult
    {
        /// <summary>Gets the template as stored before the deletion.</summary>
        public TemplateRecord Previous { get; } = Previous ?? throw new ArgumentNullException(nameof(Previous));
    }

    /// <summary>The tenant has no template with the template id; nothing changed.</summary>
    public sealed record NotFound : TemplateChangeResult;

    /// <summary>
    /// A COMPOSITION version stored in the tenant names the template (see <see cref="ITemplateLifecycle"/>); nothing
    /// changed.
    /// </summary>
    public sealed record Referenced : TemplateChangeResult;
}
