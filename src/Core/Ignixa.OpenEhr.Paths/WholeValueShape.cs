// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Checks populated RM members before a caller-supplied whole value enters the build plan.</summary>
internal sealed class WholeValueShape
{
    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, RmTypeInfo> _storageTypes = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyDictionary<object, RmTypeInfo> StorageTypes => _storageTypes;

    public BuildFinding? Check(object value, RmValueTypeResolution selected, TemplateNode? constraint, DiagnosticPath path)
    {
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var source)
            || (source != selected.Logical && source != selected.Storage))
        {
            return new BuildFinding(path, $"Supply a value of the selected type '{selected.Logical.RmName}'.");
        }

        if (selected.Logical.IsEnumeration)
        {
            return null;
        }

        // The parser has a smaller nesting limit; references can nevertheless make a recursive shape.
        if (_ancestors.Count == 128 || !_ancestors.Add(value))
        {
            return new BuildFinding(path, "The whole value is cyclic or exceeds the supported nesting depth.");
        }

        if (!_storageTypes.TryAdd(value, selected.Storage) && _storageTypes[value] != selected.Storage)
        {
            return new BuildFinding(path, "This shared value has incompatible storage types. Supply separate values.");
        }

        foreach (var attribute in source.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            var memberPath = path.Child(attribute.Name);
            if (selected.Logical.FindAttribute(attribute.Name) is not { } logical
                || selected.Storage.FindAttribute(attribute.Name) is not { } storage)
            {
                return new BuildFinding(memberPath, "The populated member is not defined by the selected RM type.");
            }

            if (CheckAttribute(member, selected.Logical, logical, storage, constraint, memberPath) is { } issue)
            {
                return issue;
            }
        }

        _ancestors.Remove(value);
        return null;
    }

    private BuildFinding? CheckAttribute(
        object member, RmTypeInfo owner, RmAttributeInfo attribute, RmAttributeInfo storage, TemplateNode? constraint, DiagnosticPath path)
    {
        var declarations = CompositionPlan.Declarations(constraint, attribute.Name);
        var descent = constraint is not null
            ? TemplateConstraintResolver.Children(constraint, attribute.Name, nodeId: null)
            : TemplateDescent.Success([]);
        if (descent.Issue is { } issue)
        {
            return new BuildFinding(path, issue.Describe());
        }

        var candidates = descent.Nodes
            .Where(n => n.Effective is not ArchetypeSlot && CompositionPlan.IsAdmitted(n, declarations)).Take(2).ToArray();
        if (candidates.Length > 1)
        {
            return new BuildFinding(path, "Write this member separately to select one template alternative.");
        }

        var candidate = candidates.SingleOrDefault();
        if (candidate is null && !CompositionPlan.AllowsTerminalWithoutChild(owner, attribute, constraint, declarations))
        {
            return new BuildFinding(path, "The template does not permit this populated member.");
        }

        if (!attribute.IsContainer)
        {
            return CheckMember(member, attribute, storage, candidate, path);
        }

        if (attribute.ContainerType is not "List" || member is not IList list || candidate is null)
        {
            return new BuildFinding(path, "The template does not permit this populated container.");
        }

        var capacity = Math.Min(CompositionPlan.Upper(candidate.Occurrences), attribute.CardinalityUpper ?? int.MaxValue);
        var templateCapacity = declarations.Where(a => CompositionPlan.Owns(a, candidate) && CompositionPlan.Upper(a.Existence) > 0)
            .Max(a => a.Cardinality is { } c ? CompositionPlan.Upper(c.Interval) : int.MaxValue);
        if (list.Count > Math.Min(capacity, templateCapacity))
        {
            return new BuildFinding(path, "The populated container exceeds its permitted occurrence count.");
        }

        for (var i = 0; i < list.Count; i++)
        {
            var itemPath = path.Position(i + 1);
            if (list[i] is not { } item)
            {
                return new BuildFinding(itemPath, "Supply a non-null list member.");
            }

            if (CheckMember(item, attribute, storage, candidate, itemPath) is { } itemIssue)
            {
                return itemIssue;
            }
        }

        return null;
    }

    private BuildFinding? CheckMember(
        object member, RmAttributeInfo attribute, RmAttributeInfo storage, TemplateNode? candidate, DiagnosticPath path)
    {
        var typeName = candidate?.Effective.RmTypeName ?? attribute.RmTypeName;
        if (attribute.TryResolveValueType(typeName, out var resolution)
            && !resolution.Logical.IsAbstract && !resolution.Logical.Conforms("PATHABLE")
            && storage.TryResolveValueType(resolution.Logical.RmName, out var storable))
        {
            return Check(member, new RmValueTypeResolution(resolution.Logical, storable.Storage), candidate, path);
        }

        return CompositionPlan.IsScalarType(attribute, candidate, typeName)
            && attribute.ElementClrType.IsInstanceOfType(member) && storage.ElementClrType.IsInstanceOfType(member)
            ? null
            : new BuildFinding(path, $"Supply a member of the selected type '{typeName}'. For a type choice, write this member separately.");
    }
}
