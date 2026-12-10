// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Compiles the pattern of each <see cref="CString"/> at most once and keeps the outcome, a matcher or
/// <see langword="null"/> for unsupported syntax, for the lifetime of that constraint. Concurrent first
/// requests share one compilation. Entries are weak on the constraint, so the parse and lifetime limits that
/// bound the constraints also bound this cache.
/// </summary>
internal sealed class StringPatternCache
{
    private readonly ConditionalWeakTable<CString, Lazy<Regex?>> _outcomes = new();
    private readonly ConditionalWeakTable<CString, Lazy<Regex?>>.CreateValueCallback _create;

    /// <param name="compile">Returns the matcher for a pattern, or <see langword="null"/> when its syntax is unsupported.</param>
    public StringPatternCache(Func<string, Regex?> compile)
    {
        _create = constraint =>
        {
            var pattern = constraint.Pattern!;
            return new Lazy<Regex?>(() => compile(pattern), LazyThreadSafetyMode.ExecutionAndPublication);
        };
    }

    /// <summary>Gets the matcher for a constraint whose <see cref="CString.Pattern"/> is not <see langword="null"/>.</summary>
    public Regex? Get(CString constraint, Action<string>? observeOptText = null)
    {
        var outcome = _outcomes.GetValue(constraint, _create);
        if (!outcome.IsValueCreated)
        {
            observeOptText?.Invoke(constraint.Pattern!);
        }

        return outcome.Value;
    }
}
