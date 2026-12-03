// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;

namespace Ignixa.OpenEhr.Rm;

/// <summary>Structural validation of RM object graphs, driven only by <see cref="RmTypeRegistry"/> metadata.</summary>
public static class RmValidator
{
    /// <summary>
    /// Walks <paramref name="root"/> and reports every violated mandatory-attribute or container
    /// lower-bound rule, in traversal order (attributes in RM order, then list/dictionary order).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Paths are instance paths built from RM attribute names (snake_case), rooted at <c>/</c>: the root
    /// object is <c>/</c>, its attribute <c>language</c> is <c>/language</c>, and nested attributes append
    /// <c>/name</c>. List elements append a 0-based index and dictionary entries append the key, both in
    /// square brackets: <c>/content[0]/data/events[1]/time</c>, <c>/details[en]/purpose</c>.
    /// </para>
    /// <para>
    /// Mandatory value-type attributes (non-nullable <c>bool</c>, <c>int</c>, ...) always carry a value and
    /// are never reported. A container that is non-null but holds fewer elements than its BMM cardinality
    /// lower bound is reported at the container's path. A non-mandatory container that is null is valid.
    /// </para>
    /// <para>
    /// A cycle cannot recurse forever, and an object reachable by several paths (a shared subgraph) is
    /// validated once, under the first path that reaches it, so cost is linear in the number of objects.
    /// Traversal is recursive: the input is assumed to come from a depth-bounded deserializer, and
    /// guarding against very deep programmatic graphs is the caller's responsibility.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="root"/> is not a registered RM type.</exception>
    public static IReadOnlyList<RmValidationIssue> CheckMandatory(object root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!RmTypeRegistry.TryGetByClrType(root.GetType(), out _))
        {
            throw new ArgumentException($"{root.GetType()} is not a registered RM type.", nameof(root));
        }

        var walk = new Walk();
        walk.Visit(root, "/");
        return walk.Issues;
    }

    private sealed class Walk
    {
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        public List<RmValidationIssue> Issues { get; } = [];

        // Values whose CLR type is not registered (strings, boxed primitives) carry no RM structure.
        public void Visit(object value, string path)
        {
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) || !_visited.Add(value))
            {
                return;
            }

            foreach (var attribute in info.Attributes)
            {
                VisitAttribute(info, attribute, value, path);
            }
        }

        private void VisitAttribute(RmTypeInfo owner, RmAttributeInfo attribute, object instance, string ownerPath)
        {
            var attributePath = ownerPath == "/" ? "/" + attribute.Name : ownerPath + "/" + attribute.Name;
            var value = attribute.Get(instance);

            if (value is null)
            {
                if (attribute.IsMandatory)
                {
                    Report(attributePath, owner, attribute, $"Mandatory attribute '{attribute.Name}' of {owner.RmName} is missing.");
                }

                return;
            }

            if (!attribute.IsContainer)
            {
                Visit(value, attributePath);
                return;
            }

            if (attribute.CardinalityLower is { } lower && value is ICollection { Count: var count } && count < lower)
            {
                Report(attributePath, owner, attribute, $"Attribute '{attribute.Name}' of {owner.RmName} has {count} elements; at least {lower} required.");
            }

            // Containers of primitives (Octet, String, ...) hold no RM objects; enumerating a binary
            // payload would box every byte.
            if (RmTypeRegistry.TryGet(attribute.RmTypeName, out _))
            {
                VisitContainer(value, attributePath);
            }
        }

        private void VisitContainer(object container, string path)
        {
            if (container is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    VisitElement(entry.Value, path + "[" + Convert.ToString(entry.Key, CultureInfo.InvariantCulture) + "]");
                }

                return;
            }

            var index = 0;
            foreach (var element in (IEnumerable)container)
            {
                VisitElement(element, path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]");
                index++;
            }
        }

        private void VisitElement(object? element, string path)
        {
            if (element is not null)
            {
                Visit(element, path);
            }
        }

        private void Report(string path, RmTypeInfo owner, RmAttributeInfo attribute, string message) =>
            Issues.Add(new RmValidationIssue(path, owner.RmName, attribute.Name, message));
    }
}
