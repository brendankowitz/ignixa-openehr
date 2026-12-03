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
    /// A cycle cannot loop forever, and an object reachable by several paths (a shared subgraph) is
    /// validated once, under the first path that reaches it, so cost is linear in the number of objects.
    /// Traversal is iterative (an explicit stack, depth-first in the order above), so graph depth is
    /// bounded only by memory, and a path string is built only when an issue is reported.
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
        walk.Run(root);
        return walk.Issues;
    }

    private sealed class Walk
    {
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        // Depth-first work list. Children are pushed in reverse so they pop in RM / index order, which
        // reproduces the order of a recursive walk: an attribute's whole subtree before the next attribute.
        private readonly Stack<Step> _pending = new();

        public List<RmValidationIssue> Issues { get; } = [];

        public void Run(object root)
        {
            _pending.Push(new Step(root, InstancePath.Root, Owner: null, Attribute: null));
            while (_pending.TryPop(out var step))
            {
                if (step.Attribute is null)
                {
                    VisitObject(step.Value, step.Path);
                }
                else
                {
                    VisitAttribute(step.Owner!, step.Attribute, step.Value, step.Path);
                }
            }
        }

        // Values whose CLR type is not registered (strings, boxed primitives) carry no RM structure.
        private void VisitObject(object value, InstancePath path)
        {
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info) || !_visited.Add(value))
            {
                return;
            }

            for (var i = info.Attributes.Count - 1; i >= 0; i--)
            {
                _pending.Push(new Step(value, path, info, info.Attributes[i]));
            }
        }

        private void VisitAttribute(RmTypeInfo owner, RmAttributeInfo attribute, object instance, InstancePath ownerPath)
        {
            var attributePath = ownerPath.Attribute(attribute.Name);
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
                _pending.Push(new Step(value, attributePath, Owner: null, Attribute: null));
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
                PushElements(value, attributePath);
            }
        }

        private void PushElements(object container, InstancePath path)
        {
            var elements = new List<Step>();
            if (container is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    AddElement(entry.Value, path.Element(Convert.ToString(entry.Key, CultureInfo.InvariantCulture)));
                }
            }
            else
            {
                var index = 0;
                foreach (var element in (IEnumerable)container)
                {
                    AddElement(element, path.Element(index.ToString(CultureInfo.InvariantCulture)));
                    index++;
                }
            }

            for (var i = elements.Count - 1; i >= 0; i--)
            {
                _pending.Push(elements[i]);
            }

            void AddElement(object? element, InstancePath elementPath)
            {
                if (element is not null)
                {
                    elements.Add(new Step(element, elementPath, Owner: null, Attribute: null));
                }
            }
        }

        private void Report(InstancePath path, RmTypeInfo owner, RmAttributeInfo attribute, string message) =>
            Issues.Add(new RmValidationIssue(path.ToString(), owner.RmName, attribute.Name, message));
    }

    /// <summary>
    /// One unit of work: visit an object (<see cref="Attribute"/> null), or visit attribute
    /// <see cref="Attribute"/> of <see cref="Owner"/> on the instance <see cref="Value"/> at <see cref="Path"/>.
    /// </summary>
    private readonly record struct Step(object Value, InstancePath Path, RmTypeInfo? Owner, RmAttributeInfo? Attribute);

    /// <summary>
    /// An instance path as a parent-linked list of segments, so building child paths is O(1) and the
    /// string (O(depth)) is only built for reported issues.
    /// </summary>
    private sealed class InstancePath
    {
        private readonly InstancePath? _parent;
        private readonly string _segment;

        private InstancePath(InstancePath? parent, string segment)
        {
            _parent = parent;
            _segment = segment;
        }

        public static InstancePath Root { get; } = new(null, string.Empty);

        public InstancePath Attribute(string name) => new(this, "/" + name);

        public InstancePath Element(string? keyOrIndex) => new(this, "[" + keyOrIndex + "]");

        public override string ToString()
        {
            if (_parent is null)
            {
                return "/";
            }

            var segments = new List<string>();
            for (var node = this; node is not null; node = node._parent)
            {
                segments.Add(node._segment);
            }

            segments.Reverse();
            return string.Concat(segments);
        }
    }
}
