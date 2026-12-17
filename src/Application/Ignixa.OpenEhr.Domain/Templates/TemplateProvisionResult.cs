// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>
/// The outcome of <see cref="ITemplateLifecycle.ProvisionAsync"/>: one <see cref="TemplateProvisionOutcome"/> per template
/// given, in the order given, so <c>Outcomes[i]</c> is the outcome of the <c>i</c>-th template.
/// </summary>
/// <param name="Outcomes">The outcomes.</param>
public sealed record TemplateProvisionResult(IReadOnlyList<TemplateProvisionOutcome> Outcomes)
{
    /// <summary>Gets the outcomes: an immutable copy of the list given on construction, in its order.</summary>
    /// <exception cref="ArgumentNullException">The list given on construction is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The list given on construction holds a value that is not a named outcome.</exception>
    public IReadOnlyList<TemplateProvisionOutcome> Outcomes { get; } = Copy(Outcomes);

    private static ImmutableArray<TemplateProvisionOutcome> Copy(IReadOnlyList<TemplateProvisionOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        // Each outcome is read once, into the copy, and checked there.
        ImmutableArray<TemplateProvisionOutcome> copy = [.. outcomes];
        foreach (TemplateProvisionOutcome outcome in copy)
        {
            if (!Enum.IsDefined(outcome))
            {
                throw new ArgumentOutOfRangeException(nameof(outcomes), outcome, "A provision outcome must be a named outcome.");
            }
        }

        return copy;
    }
}
