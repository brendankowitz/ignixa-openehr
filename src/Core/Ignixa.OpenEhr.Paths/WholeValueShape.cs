// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Checks populated RM members before a caller-supplied whole value enters the build plan.</summary>
internal static class WholeValueShape
{
    public static BuildIssue? Check(object value, RmTypeInfo type, TemplateNode? constraint, string path) =>
        CheckObject(value, type, constraint, path, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static BuildIssue? CheckObject(object value, RmTypeInfo type, TemplateNode? constraint, string path, HashSet<object> ancestors)
    {
        // The parser has a smaller nesting limit; references can nevertheless make a recursive shape.
        if (ancestors.Count == 128 || !ancestors.Add(value))
        {
            return new BuildIssue(path, "The whole value is cyclic or exceeds the supported nesting depth.");
        }

        foreach (var attribute in type.Attributes)
        {
            if (attribute.Get(value) is { } member
                && CheckAttribute(member, type, attribute, constraint, CompositionBuilder.Join(path, attribute.Name), ancestors) is { } issue)
            {
                return issue;
            }
        }

        ancestors.Remove(value);
        return null;
    }

    private static BuildIssue? CheckAttribute(
        object member, RmTypeInfo owner, RmAttributeInfo attribute, TemplateNode? constraint, string path, HashSet<object> ancestors)
    {
        var declarations = CompositionPlan.Declarations(constraint, attribute.Name);
        var descent = constraint is not null
            ? TemplateConstraintResolver.Children(constraint, attribute.Name, nodeId: null)
            : TemplateDescent.Success([]);
        if (descent.Issue is { } issue)
        {
            return new BuildIssue(path, issue.Message);
        }

        var candidates = descent.Nodes
            .Where(n => n.Effective is not ArchetypeSlot && CompositionPlan.IsAdmitted(n, declarations)).Take(2).ToArray();
        if (candidates.Length > 1)
        {
            return new BuildIssue(path, "Write this member separately to select one template alternative.");
        }

        var candidate = candidates.SingleOrDefault();
        if (candidate is null
            && !(declarations.Count == 0 && CompositionPlan.AllowsUndeclaredTerminal(owner, attribute))
            && !CompositionPlan.AllowsUnconstrainedScalar(attribute, declarations))
        {
            return new BuildIssue(path, "The template does not permit this populated member.");
        }

        if (!attribute.IsContainer)
        {
            return CheckMember(member, attribute, candidate, path, ancestors);
        }

        if (attribute.ContainerType is not "List" || member is not IList list || candidate is null)
        {
            return new BuildIssue(path, "The template does not permit this populated container.");
        }

        var capacity = Math.Min(CompositionPlan.Upper(candidate.Occurrences), attribute.CardinalityUpper ?? int.MaxValue);
        var templateCapacity = declarations.Where(a => CompositionPlan.Owns(a, candidate) && CompositionPlan.Upper(a.Existence) > 0)
            .Max(a => a.Cardinality is { } c ? CompositionPlan.Upper(c.Interval) : int.MaxValue);
        if (list.Count > Math.Min(capacity, templateCapacity))
        {
            return new BuildIssue(path, "The populated container exceeds its permitted occurrence count.");
        }

        for (var i = 0; i < list.Count; i++)
        {
            var itemPath = $"{path}[{(i + 1).ToString(CultureInfo.InvariantCulture)}]";
            if (list[i] is not { } item)
            {
                return new BuildIssue(itemPath, "Supply a non-null list member.");
            }

            if (CheckMember(item, attribute, candidate, itemPath, ancestors) is { } itemIssue)
            {
                return itemIssue;
            }
        }

        return null;
    }

    private static BuildIssue? CheckMember(
        object member, RmAttributeInfo attribute, TemplateNode? candidate, string path, HashSet<object> ancestors)
    {
        var typeName = candidate?.Effective.RmTypeName ?? attribute.RmTypeName;
        if (attribute.TryResolveValueType(typeName, out var resolution)
            && !resolution.Logical.IsAbstract && !resolution.Logical.Conforms("PATHABLE")
            && member.GetType() == resolution.Logical.ClrType)
        {
            return resolution.Logical.IsEnumeration ? null : CheckObject(member, resolution.Logical, candidate, path, ancestors);
        }

        return CompositionPlan.IsScalarType(attribute, candidate, typeName) && attribute.ElementClrType.IsInstanceOfType(member)
            ? null
            : new BuildIssue(path, $"Supply a member of the selected type '{typeName}'. For a type choice, write this member separately.");
    }
}
