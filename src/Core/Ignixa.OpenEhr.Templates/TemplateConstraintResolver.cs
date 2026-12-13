// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Descends an operational template one attribute step at a time, following ARCHETYPE_INTERNAL_REF so
/// that a reference behaves as its target constraint placed at the reference's position. This is the
/// template side of path resolution for construction and validation; <see cref="OperationalTemplate.FindByPath"/>
/// is unchanged and still stops at a reference.
/// </summary>
/// <remarks>
/// <para>
/// A reference's target path is absolute within the archetype instance that contains the reference
/// (<see cref="TemplateNode.Archetype"/>), never within the composition or another use of the same archetype
/// id. It has to be a chain of attribute and node-id steps that selects exactly one constraint without
/// entering a nested archetype root, and the target's RM type has to conform to the reference's. The path
/// may pass through other references and may end at one; they resolve in the same instance.
/// </para>
/// <para>
/// Resolving one reference follows at most <see cref="MaxHops"/> references, counting itself and every
/// reference its target path passes through or ends at. During target lookup, references whose eventual id
/// (their own, or the last node id of their target path) cannot match the step are skipped. A matching
/// reference still being resolved in the same archetype instance counts as a cycle, or as an ambiguous
/// target when something else matches the step too. Every failure is reported rather than thrown, so a broken template
/// fails the descent step that needs it without stopping descent elsewhere. Stateless and thread-safe; the
/// template model is immutable.
/// </para>
/// </remarks>
internal static class TemplateConstraintResolver
{
    /// <summary>The most references one resolution may follow; the template parser nests at most 64 deep.</summary>
    public const int MaxHops = 32;

    // Preserve the target-path limit from the original Paths resolver, not a limit on FindByPath.
    internal const int MaxTargetPathLength = 4096;

    /// <summary>
    /// The children of <paramref name="parent"/>'s effective constraint under <paramref name="attribute"/>,
    /// in document order, that match <paramref name="nodeId"/> (any child when null) by
    /// <see cref="TemplateNode.NodeId"/>. Every child reference that could match is resolved, so an anonymous
    /// reference that cannot be resolved fails the step even when the caller wants a sibling: its id, and so
    /// whether it matches, is unknown. A named reference with another id is skipped without being resolved.
    /// An attribute the constraint does not mention has no children.
    /// </summary>
    public static TemplateDescent Children(TemplateNode parent, string attribute, string? nodeId) =>
        Children(parent, parent.Effective.FindAttributes(attribute), nodeId, resolution: null, reentered: null);

    public static TemplateDescent Children(
        TemplateNode parent, CAttribute attribute, Action<long> spendWork, Action<string>? observeOptText = null) =>
        Children(parent, [attribute], nodeId: null, resolution: null, reentered: null, spendWork, observeOptText);

    internal static TemplateReferenceIssue? CheckReference(
        ArchetypeInternalRef reference, CArchetypeRoot scope, Action<long> spendWork, Action<string>? observeOptText = null) =>
        TryResolve(reference, scope, new Resolution(spendWork, observeOptText), out _, out var issue) ? null : issue;

    /// <param name="resolution">
    /// The reference resolution this step belongs to, which keeps the step inside the archetype instance;
    /// null for a caller's own descent, where each reference starts a resolution of its own.
    /// </param>
    /// <param name="reentered">
    /// Collects the references still being resolved that this step would select if they resolved; non-null
    /// exactly when <paramref name="resolution"/> is. They are left out of the result because their targets
    /// depend on this step.
    /// </param>
    private static TemplateDescent Children(
        TemplateNode parent,
        IReadOnlyList<CAttribute> constraints,
        string? nodeId,
        Resolution? resolution,
        List<ArchetypeInternalRef>? reentered,
        Action<long>? spendWork = null,
        Action<string>? observeOptText = null)
    {
        spendWork ??= resolution?.SpendWork;
        var nodes = new List<TemplateNode>();
        foreach (var constraint in constraints)
        {
            spendWork?.Invoke(1);
            foreach (var child in constraint.Children)
            {
                spendWork?.Invoke(1);
                TemplateNode node;
                if (child is ArchetypeInternalRef reference)
                {
                    if (nodeId is not null
                        && (resolution is null ? reference.NodeId : ProspectiveNodeId(reference, resolution)) is { } prospectiveId
                        && !MatchesKey(prospectiveId, nodeId, resolution))
                    {
                        continue;
                    }

                    // Every remaining active reference could match. Count it without following it again.
                    if (resolution is not null && resolution.Active.Contains((reference, parent.Archetype)))
                    {
                        reentered!.Add(reference);
                        continue;
                    }

                    if (!TryResolve(reference, parent.Archetype, resolution ?? new Resolution(spendWork, observeOptText), out var resolved, out var issue))
                    {
                        return TemplateDescent.Failure(issue);
                    }

                    node = resolved;
                }
                else if (child is CArchetypeRoot && resolution is not null)
                {
                    continue;
                }
                else
                {
                    node = TemplateNode.Direct(child, parent.Archetype);
                }

                if (nodeId is null || MatchesKey(node.NodeId, nodeId, resolution))
                {
                    nodes.Add(node);
                }
            }
        }

        return TemplateDescent.Success(nodes);
    }

    private static bool TryResolve(
        ArchetypeInternalRef reference,
        CArchetypeRoot scope,
        Resolution resolution,
        [NotNullWhen(true)] out TemplateNode? node,
        [NotNullWhen(false)] out TemplateReferenceIssue? issue)
    {
        node = null;
        resolution.SpendWork?.Invoke(1);
        resolution.Active.Add((reference, scope));
        try
        {
            if (++resolution.Hops > MaxHops)
            {
                issue = Issue(TemplateReferenceIssueKind.HopLimitExceeded, reference, scope, $"resolving it follows more than {MaxHops} references");
                return false;
            }

            if (!TryGetTargetPath(reference, resolution, out var path))
            {
                issue = Issue(TemplateReferenceIssueKind.InvalidTargetPath, reference, scope,
                    $"the target must be an absolute path of attribute and node-id steps up to {MaxTargetPathLength} characters");
                return false;
            }

            var target = TemplateNode.Direct(scope, scope);
            foreach (var (name, predicate, end) in path)
            {
                resolution.SpendWork?.Invoke(1);
                var reentered = new List<ArchetypeInternalRef>();
                var descent = Children(target, target.Effective.FindAttributesByKey(name), predicate, resolution, reentered);
                if (descent.Issue is not null)
                {
                    issue = descent.Issue;
                    return false;
                }

                var candidates = descent.Nodes.Count + reentered.Count;
                if (candidates != 1)
                {
                    var prefix = reference.TargetPath.AsMemory(0, end);
                    issue = candidates == 0
                        ? Issue(TemplateReferenceIssueKind.MissingTarget, reference, scope, $"no constraint is at '{prefix}'")
                        : Issue(TemplateReferenceIssueKind.AmbiguousTarget, reference, scope, $"{candidates} constraints are at '{prefix}'");
                    return false;
                }

                if (reentered.Count == 1)
                {
                    issue = Issue(TemplateReferenceIssueKind.Cycle, reentered[0], scope, "resolving it re-enters it");
                    return false;
                }

                target = descent.Nodes[0];
            }

            if (!Conforms(target.Effective, reference))
            {
                issue = Issue(TemplateReferenceIssueKind.IncompatibleTarget, reference, scope, $"the target is a {target.Effective.RmTypeName}");
                return false;
            }

            node = TemplateNode.Reference(reference, target);
            issue = null;
            return true;
        }
        finally
        {
            resolution.Active.Remove((reference, scope));
        }
    }

    private static bool MatchesKey(string? candidate, string key, Resolution? resolution) =>
        resolution is null ? string.Equals(candidate, key, StringComparison.Ordinal) : ReferenceEquals(candidate, key);

    // The id the reference has once resolved (TemplateNode.Reference); null when that depends on the target.
    private static string? ProspectiveNodeId(ArchetypeInternalRef reference, Resolution resolution) =>
        reference.NodeId
        ?? (TryGetTargetPath(reference, resolution, out var path) && path.Count != 0 ? path[^1].Predicate : null);

    private static bool TryGetTargetPath(
        ArchetypeInternalRef reference,
        Resolution resolution,
        [NotNullWhen(true)] out IReadOnlyList<(string Name, string? Predicate, int End)>? path)
    {
        if (reference.TargetPath.Length > MaxTargetPathLength)
        {
            path = null;
            return false;
        }

        // Preserve the established validation budget for this lookup, including malformed short paths.
        resolution.SpendWork?.Invoke(reference.TargetPath.Length);
        path = reference.TargetSegments;
        return path is not null;
    }

    internal static IReadOnlyList<(string Name, string? Predicate, int End)>? PrepareTargetPath(
        string targetPath, Action<string>? observeOptText = null)
    {
        if (targetPath.Length > MaxTargetPathLength)
        {
            return null;
        }

        try
        {
            observeOptText?.Invoke(targetPath);
            return OperationalTemplate.Segments(targetPath, reference: true);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return null;
        }
    }

    // Generic arguments conform covariantly (DV_INTERVAL<DV_QUANTITY> for DV_INTERVAL<DV_ORDERED>). A type the
    // registry does not know conforms only to the same spelling. The parser shares equal names within an OPT.
    private static bool Conforms(CObject target, ArchetypeInternalRef reference) =>
        target.ValidationType.Registered is { } info
            ? reference.ValidationType.Accepts(info)
            : ReferenceEquals(target.RmTypeName, reference.RmTypeName);

    private static TemplateReferenceIssue Issue(TemplateReferenceIssueKind kind, ArchetypeInternalRef reference, CArchetypeRoot scope, DiagnosticText detail) =>
        new(kind, reference, scope, detail);

    /// <summary>
    /// One top-level reference resolution: how many references it has followed, and the references still being
    /// resolved, keyed by archetype instance so that re-entry is judged per instance.
    /// </summary>
    private sealed class Resolution(Action<long>? spendWork, Action<string>? observeOptText)
    {
        public Action<long>? SpendWork { get; } = spendWork;

        public Action<string>? ObserveOptText { get; } = observeOptText;

        public HashSet<(ArchetypeInternalRef Reference, CArchetypeRoot Scope)> Active { get; } = [];

        public int Hops { get; set; }
    }
}
