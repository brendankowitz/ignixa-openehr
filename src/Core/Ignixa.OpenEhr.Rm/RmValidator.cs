// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;

namespace Ignixa.OpenEhr.Rm;

/// <summary>Validation of RM object graphs, driven only by <see cref="RmTypeRegistry"/> metadata.</summary>
public static class RmValidator
{
    /// <summary>
    /// Walks <paramref name="root"/> and reports every violated mandatory-attribute or container
    /// lower-bound rule, in traversal order (attributes in RM order, then list/dictionary order).
    /// Issues carry the rule <see cref="RmValidationRules.Mandatory"/>, <see cref="RmValidationRules.Cardinality"/>
    /// or <see cref="RmValidationRules.NullElement"/>; lexical and value invariants are checked by <see cref="Validate"/>.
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
    /// A null element of a container of reference-type elements (RM objects, strings), or a null
    /// dictionary value, is reported at the element's path (<c>/items[0]</c>, <c>/details[en]</c>) and does
    /// not count towards the lower bound.
    /// </para>
    /// <para>
    /// Only objects whose exact CLR type is registered are walked. Nested values of other types, such as
    /// strings, boxed primitives or subclasses of RM types defined outside this library, are skipped, and
    /// so are their own attributes.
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
    public static IReadOnlyList<RmValidationIssue> CheckMandatory(object root) => Run(root, checkInvariants: false);

    /// <summary>
    /// Reports everything <see cref="CheckMandatory"/> reports plus every violated RM lexical form and primitive invariant
    /// that holds whatever template constrains the data: ISO 8601 temporal text with real calendar values, identifier
    /// syntax, and BMM data-value invariants. <see cref="RmValidationRules"/> lists each rule id.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Traversal, path format, shared-subgraph and cycle handling, and skipped CLR types are those of
    /// <see cref="CheckMandatory"/>, and all issues come in one traversal order. A rule on an attribute's value is reported
    /// at the attribute's path (<c>/context/start_time/value</c>) and is checked only when the value is non-null, so a
    /// missing mandatory value is reported once, as <see cref="RmValidationRules.Mandatory"/>. A rule on a whole object
    /// (for example that a <c>PARTY_IDENTIFIED</c> has a name, identifiers or an external reference) is reported at the
    /// object's path, with an empty <see cref="RmValidationIssue.AttributeName"/>, before the issues of its attributes. A rule
    /// that depends on where a value sits (the formalism a <c>DV_PERIODIC_TIME_SPECIFICATION</c> requires of its
    /// <c>DV_PARSABLE</c>) is checked for every reference that imposes it, even on an object shared with, and first validated
    /// under, another path.
    /// </para>
    /// <para>
    /// Values are only read, never normalised or rewritten. Messages name the rule and attribute but never the offending
    /// value, so they are safe to log.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is null.</exception>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="root"/> is not a registered RM type.</exception>
    public static IReadOnlyList<RmValidationIssue> Validate(object root) => Run(root, checkInvariants: true);

    private static List<RmValidationIssue> Run(object root, bool checkInvariants)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!RmTypeRegistry.TryGetByClrType(root.GetType(), out _))
        {
            throw new ArgumentException($"{root.GetType()} is not a registered RM type.", nameof(root));
        }

        var walk = new Walk(checkInvariants);
        walk.Run(root);
        return walk.Issues;
    }

    private sealed class Walk(bool checkInvariants)
    {
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        // Depth-first work list. Children are pushed in reverse so they pop in RM / index order, which
        // reproduces the order of a recursive walk: an attribute's whole subtree before the next attribute.
        private readonly Stack<Step> _pending = new();

        public List<RmValidationIssue> Issues { get; } = [];

        public void Run(object root)
        {
            _pending.Push(Step.Object(root, InstancePath.Root));
            while (_pending.TryPop(out var step))
            {
                switch (step.Kind)
                {
                    case StepKind.Object:
                        VisitObject(step.Value!, step.Path, step.Context);
                        break;
                    case StepKind.Attribute:
                        VisitAttribute(step.Owner!, step.Attribute!, step.Value!, step.Path, step.Context);
                        break;
                    case StepKind.ContextualAttribute:
                        VisitContextualAttribute(step.Owner!, step.Attribute!, step.Value!, step.Path, step.Context!);
                        break;
                    case StepKind.NullElement:
                        Report(step.Path, step.Owner!.RmName, step.Attribute!.Name, $"Element of '{step.Attribute!.Name}' of {step.Owner!.RmName} is null.", RmValidationRules.NullElement);
                        break;
                }
            }
        }

        // Values whose CLR type is not registered (strings, boxed primitives, subclasses defined outside
        // this library) carry no RM structure the registry knows, so they are not walked.
        private void VisitObject(object value, InstancePath path, IReadOnlyList<RmInvariant>? context)
        {
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var info))
            {
                return;
            }

            if (!_visited.Add(value))
            {
                // A shared object's own rules ran once, under its first path, but a context belongs to the reference that
                // reaches it, so each later reference with a context still gets its contextual checks.
                PushContextualAttributes(info, value, path, context);
                return;
            }

            if (checkInvariants)
            {
                foreach (var invariant in RmInvariants.Of(info))
                {
                    if (!invariant.Holds(value, null))
                    {
                        Report(path, info.RmName, string.Empty, $"{info.RmName} {invariant.Violation}.", invariant.Rule);
                    }
                }
            }

            for (var i = info.Attributes.Count - 1; i >= 0; i--)
            {
                _pending.Push(new Step(StepKind.Attribute, value, path, info, info.Attributes[i], context));
            }
        }

        private void PushContextualAttributes(RmTypeInfo info, object value, InstancePath path, IReadOnlyList<RmInvariant>? context)
        {
            if (context is not { Count: > 0 })
            {
                return;
            }

            for (var i = info.Attributes.Count - 1; i >= 0; i--)
            {
                var attribute = info.Attributes[i];
                if (context.Any(invariant => invariant.ContextualAttribute == attribute.Name))
                {
                    _pending.Push(new Step(StepKind.ContextualAttribute, value, path, info, attribute, context));
                }
            }
        }

        // Only the contextual rules, on the non-null value; everything else about the attribute was reported on the first visit.
        private void VisitContextualAttribute(RmTypeInfo owner, RmAttributeInfo attribute, object instance, InstancePath ownerPath, IReadOnlyList<RmInvariant> context)
        {
            if (attribute.Get(instance) is not { } value)
            {
                return;
            }

            var attributePath = ownerPath.Attribute(attribute.Name);
            foreach (var invariant in context)
            {
                if (invariant.ContextualAttribute == attribute.Name)
                {
                    CheckValue(owner, attribute, instance, value, attributePath, invariant);
                }
            }
        }

        private void VisitAttribute(RmTypeInfo owner, RmAttributeInfo attribute, object instance, InstancePath ownerPath, IReadOnlyList<RmInvariant>? context)
        {
            var attributePath = ownerPath.Attribute(attribute.Name);
            var value = attribute.Get(instance);

            if (value is null)
            {
                if (attribute.IsMandatory)
                {
                    Report(attributePath, owner.RmName, attribute.Name, $"Mandatory attribute '{attribute.Name}' of {owner.RmName} is missing.", RmValidationRules.Mandatory);
                }

                return;
            }

            if (checkInvariants)
            {
                CheckValue(owner, attribute, instance, value, attributePath, context);
            }

            if (!attribute.IsContainer)
            {
                _pending.Push(Step.Object(value, attributePath, checkInvariants ? RmInvariants.ContextOf(attribute) : null));
                return;
            }

            // Containers of value-type elements (Octet as byte[], ...) cannot hold null, so only their size is
            // checked: enumerating a binary payload would box every byte. Every other container is enumerated
            // so that null elements are reported and do not count towards the lower bound; only containers of
            // RM objects are walked further.
            var elements = attribute.ElementClrType.IsValueType ? null : Elements(value, attributePath);
            var count = elements?.Count(e => e.Value is not null) ?? (value as ICollection)?.Count;
            if (attribute.CardinalityLower is { } lower && count < lower)
            {
                Report(attributePath, owner.RmName, attribute.Name, $"Attribute '{attribute.Name}' of {owner.RmName} has {count} elements; at least {lower} required.", RmValidationRules.Cardinality);
            }

            var holdsRmObjects = RmTypeRegistry.TryGet(attribute.RmTypeName, out _);
            for (var i = (elements?.Count ?? 0) - 1; i >= 0; i--)
            {
                var (element, elementPath) = elements![i];
                if (element is null)
                {
                    _pending.Push(new Step(StepKind.NullElement, null, elementPath, owner, attribute));
                }
                else if (holdsRmObjects)
                {
                    _pending.Push(Step.Object(element, elementPath));
                }
            }
        }

        /// <summary>List elements with their index paths, or dictionary values with their key paths, in order.</summary>
        private static List<(object? Value, InstancePath Path)> Elements(object container, InstancePath path)
        {
            var elements = new List<(object? Value, InstancePath Path)>();
            if (container is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    elements.Add((entry.Value, path.Element(Convert.ToString(entry.Key, CultureInfo.InvariantCulture))));
                }

                return elements;
            }

            var index = 0;
            foreach (var element in (IEnumerable)container)
            {
                elements.Add((element, path.Element(index.ToString(CultureInfo.InvariantCulture))));
                index++;
            }

            return elements;
        }

        // The attribute's own rules first, then those its owner's context imposes on it (catalogue order within each).
        private void CheckValue(RmTypeInfo owner, RmAttributeInfo attribute, object instance, object value, InstancePath attributePath, IReadOnlyList<RmInvariant>? context)
        {
            foreach (var invariant in RmInvariants.Of(attribute))
            {
                CheckValue(owner, attribute, instance, value, attributePath, invariant);
            }

            foreach (var invariant in context ?? [])
            {
                if (invariant.ContextualAttribute == attribute.Name)
                {
                    CheckValue(owner, attribute, instance, value, attributePath, invariant);
                }
            }
        }

        private void CheckValue(RmTypeInfo owner, RmAttributeInfo attribute, object instance, object value, InstancePath attributePath, RmInvariant invariant)
        {
            if (!invariant.Holds(instance, value))
            {
                Report(attributePath, owner.RmName, attribute.Name, $"Attribute '{attribute.Name}' of {owner.RmName} {invariant.Violation}.", invariant.Rule);
            }
        }

        private void Report(InstancePath path, string rmTypeName, string attributeName, string message, string rule) =>
            Issues.Add(new RmValidationIssue(path.ToString(), rmTypeName, attributeName, message) { Rule = rule });
    }

    private enum StepKind
    {
        /// <summary>Walk the object <see cref="Step.Value"/> found at <see cref="Step.Path"/>.</summary>
        Object,

        /// <summary>Check <see cref="Step.Attribute"/> of <see cref="Step.Owner"/> on the instance <see cref="Step.Value"/>.</summary>
        Attribute,

        /// <summary>
        /// Run only the contextual rules of <see cref="Step.Context"/> on <see cref="Step.Attribute"/> of an object already
        /// walked under another path.
        /// </summary>
        ContextualAttribute,

        /// <summary>Report the null element at <see cref="Step.Path"/> of container <see cref="Step.Attribute"/>.</summary>
        NullElement,
    }

    /// <summary>One unit of work; see <see cref="StepKind"/> for which members each kind uses.</summary>
    /// <param name="Context">
    /// Contextual rules (see <see cref="RmInvariant.ContextualAttribute"/>) that the attribute holding this object imposes on
    /// the object's attributes; carried from the object step to its attribute steps. An object shared by several parents is
    /// walked once, under the first path that reaches it, but every later reference that carries a context still gets the
    /// contextual checks, at that reference's path.
    /// </param>
    private readonly record struct Step(
        StepKind Kind, object? Value, InstancePath Path, RmTypeInfo? Owner, RmAttributeInfo? Attribute, IReadOnlyList<RmInvariant>? Context = null)
    {
        public static Step Object(object value, InstancePath path, IReadOnlyList<RmInvariant>? context = null) =>
            new(StepKind.Object, value, path, null, null, context);
    }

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
