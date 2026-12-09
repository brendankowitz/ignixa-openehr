// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A cumulative limit for a sequence of composition validations.</summary>
/// <remarks>Use one instance per batch. Do not share it between concurrent calls.</remarks>
public sealed class TemplateValidationWorkBudget
{
    private int _remaining;

    /// <summary>Creates a budget with a positive number of work units.</summary>
    public TemplateValidationWorkBudget(int maxWorkUnits)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWorkUnits);
        _remaining = maxWorkUnits;
    }

    internal bool TrySpend(long units)
    {
        if (units > _remaining)
        {
            _remaining = 0;
            return false;
        }

        _remaining -= (int)units;
        return true;
    }
}
