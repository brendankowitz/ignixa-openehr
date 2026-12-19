// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>Construction checks and rendering shared by the syntax nodes.</summary>
internal static class FlatNodes
{
    /// <summary>Returns <paramref name="items"/> when it is initialized and holds no <see langword="null"/> element.</summary>
    /// <exception cref="ArgumentException">The array is uninitialized or holds a <see langword="null"/> element.</exception>
    public static ImmutableArray<T> Elements<T>(ImmutableArray<T> items, string parameterName)
        where T : class
    {
        if (items.IsDefault || items.Contains(null!))
        {
            throw new ArgumentException("The list is uninitialized or holds a null element.", parameterName);
        }

        return items;
    }

    /// <summary>Appends <c>|suffix</c> for each suffix, in order.</summary>
    public static StringBuilder AppendSuffixes(this StringBuilder builder, ImmutableArray<FlatSuffix> suffixes)
    {
        foreach (FlatSuffix suffix in suffixes)
        {
            builder.Append('|').Append(suffix);
        }

        return builder;
    }
}
