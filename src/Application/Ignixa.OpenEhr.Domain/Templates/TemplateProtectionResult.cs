// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>
/// The outcome of <see cref="ITemplateLifecycle.ProtectAsync"/>: the template ids whose stored template was missing or of
/// another revision than stated, so that nothing changed; none when the protection was applied.
/// </summary>
/// <param name="MismatchedTemplateIds">The mismatched template ids.</param>
public sealed record TemplateProtectionResult(IReadOnlyList<string> MismatchedTemplateIds)
{
    /// <summary>The protection was applied.</summary>
    public static readonly TemplateProtectionResult Protected = new([]);

    /// <summary>
    /// Gets the mismatched template ids: an immutable copy of the list given on construction, each id once, in ordinal
    /// order, so every store answers one mismatch alike.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list given on construction is null.</exception>
    /// <exception cref="ArgumentException">The list given on construction holds a null id.</exception>
    public IReadOnlyList<string> MismatchedTemplateIds { get; } = Copy(MismatchedTemplateIds);

    /// <summary>Gets a value indicating whether the protection was applied (no template id mismatched).</summary>
    public bool IsSuccess => MismatchedTemplateIds.Count == 0;

    private static ImmutableArray<string> Copy(IReadOnlyList<string> templateIds)
    {
        ArgumentNullException.ThrowIfNull(templateIds);

        // Each id is read once, into the copy, and checked there.
        ImmutableArray<string> copy = [.. templateIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (copy.Any(templateId => templateId is null))
        {
            throw new ArgumentException("A mismatched template id must not be null.", nameof(templateIds));
        }

        return copy;
    }
}
