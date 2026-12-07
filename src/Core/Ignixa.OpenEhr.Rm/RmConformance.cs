// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>RM type conformance including generic arguments, over registry metadata only.</summary>
internal static class RmConformance
{
    /// <summary>The RM name of the unconstrained type; every type conforms to it.</summary>
    public const string Any = "Any";

    /// <summary>
    /// Whether instances of <paramref name="type"/> conform to the RM type named <paramref name="target"/>
    /// (canonical spelling): the type or one of its ancestors has the target's generic name, and its
    /// generic arguments conform one by one to the target's (covariantly, so <c>HISTORY&lt;ITEM_TREE&gt;</c>
    /// conforms to <c>HISTORY&lt;ITEM_STRUCTURE&gt;</c>, while <c>IMPORTED_VERSION&lt;COMPOSITION&gt;</c>
    /// does not conform to <c>VERSION&lt;X_CONTRIBUTION&gt;</c>). Primitive targets other than <c>Any</c>
    /// are never matched by a registered type.
    /// </summary>
    public static bool ConformsTo(RmTypeInfo type, string target)
    {
        if (target == Any)
        {
            return true;
        }

        var targetGenericName = RmTypeNames.GenericName(target);
        var targetArguments = RmTypeNames.Arguments(target);
        return type.Ancestors
            .Prepend(type.RmName)
            .Any(name => RmTypeNames.GenericName(name) == targetGenericName && ArgumentsConform(RmTypeNames.Arguments(name), targetArguments));
    }

    private static bool ArgumentsConform(IReadOnlyList<string> actual, IReadOnlyList<string> required) =>
        required.Count == 0
        || (actual.Count == required.Count && actual.Zip(required).All(pair => ArgumentConforms(pair.First, pair.Second)));

    private static bool ArgumentConforms(string actual, string required) =>
        actual == required
        || required == Any
        || (RmTypeRegistry.TryGet(actual, out var actualType) && ConformsTo(actualType, required));
}
