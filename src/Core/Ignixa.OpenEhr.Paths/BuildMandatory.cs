// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>
/// Checks the registry's mandatory, container lower-bound and null-member rules at planned occurrence paths.
/// RmValidator.CheckMandatory returns a completed list; it cannot honor the build's remaining allowance.
/// </summary>
internal static class BuildMandatory
{
    public static void Check(object value, PlannedOccurrence root, BuildDiagnostics issues)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IEnumerator<Member>>();
        Push(new Member(value, root.Path, root));
        try
        {
            while (!issues.Truncated && pending.Count != 0)
            {
                var frame = pending.Peek();
                if (frame.MoveNext())
                {
                    Push(frame.Current);
                }
                else
                {
                    pending.Pop();
                    frame.Dispose();
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var frame))
            {
                frame.Dispose();
            }
        }

        void Push(Member member)
        {
            if (RmTypeRegistry.TryGetByClrType(member.Value.GetType(), out var type) && visited.Add(member.Value))
            {
                pending.Push(Members(member, type, issues).GetEnumerator());
            }
        }
    }

    private static IEnumerable<Member> Members(Member owner, RmTypeInfo type, BuildDiagnostics issues)
    {
        foreach (var attribute in type.Attributes)
        {
            if (issues.Truncated)
            {
                yield break;
            }

            var children = owner.Plan?.Children.GetValueOrDefault(attribute.Name);
            var child = attribute.IsContainer ? null : children?.FirstOrDefault();
            var path = child?.Path ?? owner.Path.Child(attribute.Name);
            var value = attribute.Get(owner.Value);
            if (value is null)
            {
                if (attribute.IsMandatory)
                {
                    issues.Add(path, $"Mandatory attribute '{attribute.Name}' of {type.RmName} is missing.");
                }
            }
            else if (!attribute.IsContainer)
            {
                yield return new Member(value, path, child);
            }
            else
            {
                foreach (var member in Elements((ICollection)value, path, type, attribute, children, issues))
                {
                    yield return member;
                }
            }
        }
    }

    private static IEnumerable<Member> Elements(ICollection container, DiagnosticPath path, RmTypeInfo type,
        RmAttributeInfo attribute, List<PlannedOccurrence>? children, BuildDiagnostics issues)
    {
        if (attribute.CardinalityLower is { } lower)
        {
            var values = (container as IDictionary)?.Values ?? container;
            int count = attribute.ElementClrType.IsValueType ? values.Count : values.Cast<object?>().Count(v => v is not null);
            if (count < lower)
            {
                issues.Add(path, $"Attribute '{attribute.Name}' of {type.RmName} has {count} elements; at least {lower} required.");
            }
        }

        if (attribute.ElementClrType.IsValueType)
        {
            yield break;
        }

        bool holdsObjects = RmTypeRegistry.TryGet(attribute.RmTypeName, out _);
        int index = 0;
        foreach (var (value, key) in Entries(container))
        {
            if (issues.Truncated)
            {
                yield break;
            }

            var child = children is not null && index < children.Count ? children[index] : null;
            if (value is null || holdsObjects)
            {
                var location = child?.Path ?? (key is null ? path.Position(index) : path.Predicate(key));
                if (value is null)
                {
                    issues.Add(location, $"Element of '{attribute.Name}' of {type.RmName} is null.");
                }
                else
                {
                    yield return new Member(value, location, child);
                }
            }

            index++;
        }
    }

    private static IEnumerable<(object? Value, string? Key)> Entries(ICollection container)
    {
        if (container is IDictionary dictionary)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                yield return (entry.Value, (string)entry.Key);
            }
        }
        else
        {
            foreach (var value in container)
            {
                yield return (value, null);
            }
        }
    }

    private readonly record struct Member(object Value, DiagnosticPath Path, PlannedOccurrence? Plan);
}
