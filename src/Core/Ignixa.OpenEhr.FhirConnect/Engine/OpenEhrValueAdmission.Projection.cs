// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Projection (DECISION p11-value-projection): drops from a value the optional RM members that <see cref="Check"/> would
/// refuse only because the selected constraint does not declare them, before the value is staged.
/// </summary>
internal sealed partial class OpenEhrValueAdmission
{
    /// <summary>
    /// <paramref name="value"/> without each populated, optional RM member whose constraint declares no attribute for it
    /// and that the builder does not write undeclared (a <c>C_DV_QUANTITY</c> list row covers its scalar members). The
    /// walk follows <see cref="Shape"/> exactly: it descends into a kept member only where the check would, with the
    /// same constraint, so it drops nothing the check accepts. A declared member and a mandatory one are never dropped,
    /// and nothing is added; whatever the check refuses for another reason (another type, alternatives, a declared but
    /// prohibited member, a cycle, nesting) is left in place for it to refuse.
    /// </summary>
    /// <param name="charge">Reserves work from the plan before visiting alternatives, values, members, list items or copies.</param>
    /// <param name="dropped">Receives the path of each dropped member relative to the leaf, built of RM attribute names (for example <c>units_system</c> or <c>defining_code/preferred_term</c>), each path once.</param>
    /// <returns>
    /// The value to stage: <paramref name="value"/> itself when nothing is dropped, otherwise a copy that shares every
    /// unchanged part (the given objects are never modified). Null when the work budget ran out.
    /// </returns>
    public static object? Project(OpenEhrTarget leaf, object value, Func<long, bool> charge, List<string> dropped)
    {
        if (Select(leaf, value, charge, out var choice, out _) is { } refused)
        {
            return refused.Code == FhirConnectIssueCodes.MappingLimit ? null : value;
        }

        return choice.Type is { } selected ? new OpenEhrValueAdmission(charge).Project(value, selected, choice.Node, string.Empty, dropped) : value;
    }

    // An undeclared member that Attribute refuses: no attribute of the constraint names it and the builder does not
    // write it undeclared. Only an optional one is dropped (DECISION p11-value-projection).
    private static bool IsUndeclaredOptional(RmTypeInfo owner, RmAttributeInfo attribute, CObject? constraint, List<CAttribute> declarations) =>
        declarations.Count == 0 && !attribute.IsMandatory && !AllowsTerminalWithoutChild(owner, attribute, constraint, declarations);

    // A shallow copy of the value with its changed members replaced (a dropped member by null).
    private static object Copy(RmTypeInfo type, object value, Dictionary<RmAttributeInfo, object?> changed)
    {
        var copy = type.Create();
        foreach (var attribute in type.Attributes)
        {
            attribute.Set(copy, changed.TryGetValue(attribute, out var replacement) ? replacement : attribute.Get(value));
        }

        return copy;
    }

    // Mirrors Shape. Null only when the work budget ran out.
    private object? Project(object value, RmValueTypeResolution selected, CObject? constraint, string path, List<string> dropped)
    {
        if (!_charge(1))
        {
            return null;
        }

        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var source) || (source != selected.Logical && source != selected.Storage)
            || selected.Logical.IsEnumeration || !_ancestors.Add(value))
        {
            return value;
        }

        if (_ancestors.Count > MaxDepth)
        {
            _ancestors.Remove(value);
            return value;
        }

        Dictionary<RmAttributeInfo, object?>? changed = null;
        foreach (var attribute in source.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            if (!_charge(1))
            {
                return null;
            }

            if (selected.Logical.FindAttribute(attribute.Name) is not { } logical || selected.Storage.FindAttribute(attribute.Name) is not { } storage)
            {
                continue;
            }

            var declarations = Declarations(constraint, logical.Name);
            object? projected = null;
            if (IsUndeclaredOptional(selected.Logical, logical, constraint, declarations))
            {
                // Items of one list repeat the same member paths; each path is kept once.
                var memberPath = path + logical.Name;
                if (!dropped.Contains(memberPath, StringComparer.Ordinal))
                {
                    dropped.Add(memberPath);
                }
            }
            else if ((projected = ProjectAttribute(member, selected.Logical, logical, storage, constraint, declarations, path + logical.Name + "/", dropped)) is null)
            {
                return null;
            }

            if (!ReferenceEquals(projected, member))
            {
                (changed ??= []).Add(attribute, projected);
            }
        }

        _ancestors.Remove(value);
        if (changed is null)
        {
            return value;
        }

        return _charge(source.Attributes.Count) ? Copy(source, value, changed) : null;
    }

    // Mirrors Attribute for a member that is kept. Null only when the work budget ran out.
    private object? ProjectAttribute(
        object member, RmTypeInfo owner, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? constraint, List<CAttribute> declarations, string path, List<string> dropped)
    {
        var candidates = Candidates(declarations);
        if (candidates.Length > 1 || candidates.Any(candidate => candidate is ArchetypeInternalRef))
        {
            return member;
        }

        var candidate = candidates.SingleOrDefault();
        if (candidate is null && !AllowsTerminalWithoutChild(owner, attribute, constraint, declarations))
        {
            return member;
        }

        if (!attribute.IsContainer)
        {
            return ProjectMember(member, attribute, storage, candidate, path, dropped);
        }

        if (attribute.ContainerType is not "List" || member is not IList list || candidate is null)
        {
            return member;
        }

        IList? copy = null;
        for (var i = 0; i < list.Count; i++)
        {
            if (!_charge(1))
            {
                return null;
            }

            if (list[i] is not { } item)
            {
                return member;
            }

            if (ProjectMember(item, attribute, storage, candidate, path, dropped) is not { } projected)
            {
                return null;
            }

            if (copy is null && !ReferenceEquals(projected, item))
            {
                // Charged before the earlier items are copied over.
                if (!_charge(i))
                {
                    return null;
                }

                copy = (IList)attribute.CreateContainer();
                for (var j = 0; j < i; j++)
                {
                    copy.Add(list[j]);
                }
            }

            copy?.Add(projected);
        }

        return copy ?? member;
    }

    // Mirrors Member: a scalar has no members to drop.
    private object? ProjectMember(object member, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? candidate, string path, List<string> dropped) =>
        ValueTypeOf(attribute, storage, candidate) is { } valueType ? Project(member, valueType, candidate, path, dropped) : member;
}
