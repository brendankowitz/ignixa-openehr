// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>Resource limits and code-reference policy for a single composition validation.</summary>
public sealed record TemplateValidationOptions
{
    internal TimeProvider PatternClock { get; init; } = TimeProvider.System;

    /// <summary>Maximum work units shared by alternative matching and occurrence assignment. Default 100,000.</summary>
    public int MaxWorkUnits
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            field = value;
        }
    } = 100_000;

    /// <summary>
    /// Gets the host's code set membership source for <c>C_CODE_REFERENCE</c> constraints, or <see langword="null"/>
    /// to use the configured no-provider policy for value sets.
    /// </summary>
    public ICodeReferenceMembership? CodeReferenceMembership { get; init; }

    /// <summary>Gets the no-provider policy for value sets. Defaults to requiring a provider.</summary>
    public ValueSetMembershipPolicy ValueSetMembershipPolicy { get; init; }
}
