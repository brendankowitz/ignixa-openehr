// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// Resolves a value's RM type name against a declared RM type and the CLR type that must store it; the
/// rules are documented on <see cref="RmAttributeInfo.TryResolveValueType"/>, and shared with
/// <see cref="RmTypeInfo.TryResolveValueType"/>, where the declared type is the type itself.
/// </summary>
internal static class RmValueTypeResolver
{
    public static bool TryResolve(string declaredRmTypeName, Type storageClrType, string rmTypeName, [NotNullWhen(true)] out RmValueTypeResolution? resolution)
    {
        resolution = null;
        var logical = ResolveLogical(declaredRmTypeName, RmTypeNames.Normalize(rmTypeName));
        if (logical is null || !RmConformance.ConformsTo(logical, declaredRmTypeName))
        {
            return false;
        }

        var storage = storageClrType.IsAssignableFrom(logical.ClrType) ? logical : UniqueStorableClosure(storageClrType, logical.RmGenericName);
        if (storage is null)
        {
            return false;
        }

        resolution = new RmValueTypeResolution(logical, storage);
        return true;
    }

    private static RmTypeInfo? ResolveLogical(string declaredRmTypeName, string rmTypeName)
    {
        var isBareGenericName = RmTypeNames.Arguments(rmTypeName).Count == 0
            && RmTypeRegistry.TryGet(rmTypeName, out var defaultClosure)
            && defaultClosure.RmName != rmTypeName;
        if (!isBareGenericName)
        {
            return RmTypeRegistry.TryGet(rmTypeName, out var named) ? named : null;
        }

        if (RmTypeNames.GenericName(declaredRmTypeName) == rmTypeName)
        {
            return RmTypeRegistry.TryGet(declaredRmTypeName, out var declared) ? declared : null;
        }

        var declaredArguments = RmTypeNames.Arguments(declaredRmTypeName);
        if (declaredArguments.Count > 0
            && RmTypeRegistry.TryGet($"{rmTypeName}<{string.Join(",", declaredArguments)}>", out var closedLikeDeclared)
            && RmConformance.ConformsTo(closedLikeDeclared, declaredRmTypeName))
        {
            return closedLikeDeclared;
        }

        return RmTypeRegistry.Get(rmTypeName);
    }

    private static RmTypeInfo? UniqueStorableClosure(Type storageClrType, string rmGenericName)
    {
        var candidates = RmTypeRegistry.ClosuresOf(rmGenericName).Where(c => storageClrType.IsAssignableFrom(c.ClrType)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }
}
