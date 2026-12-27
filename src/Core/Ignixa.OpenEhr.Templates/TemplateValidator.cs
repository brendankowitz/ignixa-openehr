// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

/// <summary>Validates an existing typed composition against an OPT without modifying either input or consulting external services.</summary>
public static class TemplateValidator
{
    private static readonly TemplateValidationOptions DefaultOptions = new();

    /// <summary>Returns deterministic, path-bearing findings. An empty result means the supported constraints pass.</summary>
    /// <remarks>Keep the RM graph unchanged during validation. Use <see cref="RmValidator"/> separately for general RM invariants.</remarks>
    public static IReadOnlyList<TemplateValidationIssue> Validate(Composition composition, OperationalTemplate template) =>
        Validate(composition, template, DefaultOptions);

    /// <summary>Validates a composition using the specified resource limits.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static IReadOnlyList<TemplateValidationIssue> Validate(
        Composition composition, OperationalTemplate template, TemplateValidationOptions options,
        CancellationToken cancellationToken = default) =>
        ValidateCore(composition, template, options, null, cancellationToken);

    /// <summary>Validates with both a cumulative batch budget and the specified per-composition limit.</summary>
    public static IReadOnlyList<TemplateValidationIssue> Validate(
        TemplateValidationWorkBudget sharedBudget, Composition composition, OperationalTemplate template,
        TemplateValidationOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sharedBudget);
        return ValidateCore(composition, template, options, sharedBudget, cancellationToken);
    }

    internal static IReadOnlyList<TemplateValidationIssue> ValidateCore(
        Composition composition, OperationalTemplate template, TemplateValidationOptions options,
        TemplateValidationWorkBudget? sharedBudget, CancellationToken cancellationToken, DiagnosticBudget? diagnosticBudget = null,
        Action<string>? observeOptText = null)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var issues = new ReportedFindings(diagnosticBudget ?? new DiagnosticBudget());
        var walk = new Walk(template.TemplateId, options, sharedBudget, observeOptText, cancellationToken);
        try
        {
            foreach (var issue in template.Issues)
            {
                cancellationToken.ThrowIfCancellationRequested();
                issues.Add(DiagnosticPath.Root, issue.Code, $"OPT {issue.LineNumber}:{issue.LinePosition}: {DiagnosticText.FromProse(issue.Message)}");
            }

            if (!ConstraintValue.InRange(1, template.Definition.Occurrences))
            {
                issues.Add(DiagnosticPath.Root, "occurrences", "The composition does not satisfy the root occurrence bound.");
            }

            CheckReferences(template.Definition, issues, walk.SpendWork, observeOptText);
            walk.Visit(composition, TemplateNode.Root(template), DiagnosticPath.Root, issues);
        }
        catch (WorkBudgetExceededException e)
        {
            issues.ReplaceWithWorkLimit(e.Path);
        }
        catch (DiagnosticLimitException)
        {
            issues.Truncate();
        }

        return issues.Result(cancellationToken);
    }

    private static void CheckReferences(
        CArchetypeRoot definition, Findings issues, Action<DiagnosticPath, long> spendWork,
        Action<string>? observeOptText)
    {
        var paths = new Dictionary<ArchetypeInternalRef, DiagnosticPath>();
        var failures = new List<(ArchetypeInternalRef Declaration, TemplateReferenceIssue Issue)>();
        var reported = new HashSet<(ArchetypeInternalRef, TemplateReferenceIssueKind)>();
        VisitDeclarations(definition, definition, DiagnosticPath.Root);
        foreach (var (declaration, failure) in failures)
        {
            DiagnosticText message = failure.Kind == TemplateReferenceIssueKind.HopLimitExceeded
                ? $"Resolution from this declaration exceeded the {TemplateConstraintResolver.MaxHops}-reference limit before '{paths[failure.Reference]}'."
                : failure.Describe();
            issues.Add(paths[declaration], "internal-reference", message);
        }

        // Follow only the declared tree (parser depth <= 64). The resolver independently bounds reference
        // lookup; recursively expanding resolved targets here would not terminate for legal recursive shapes.
        void VisitDeclarations(CObject node, CArchetypeRoot scope, DiagnosticPath path)
        {
            spendWork(path, 1);
            if (node is ArchetypeInternalRef reference)
            {
                paths.Add(reference, path);
                if (TemplateConstraintResolver.CheckReference(reference, scope, units => spendWork(path, units), observeOptText) is { } issue)
                {
                    // Hop exhaustion belongs to the resolution as a whole; the final step may resolve on its own.
                    var declaration = issue.Kind == TemplateReferenceIssueKind.HopLimitExceeded ? reference : issue.Reference;
                    if (reported.Add((declaration, issue.Kind)))
                    {
                        failures.Add((declaration, issue));
                    }
                }

                return;
            }

            foreach (var attribute in node.Children)
            {
                var attributePath = path.Child(attribute.RmAttributeName);
                spendWork(attributePath, 1);
                foreach (var child in attribute.Children)
                {
                    var childId = (child as CArchetypeRoot)?.ArchetypeId ?? child.NodeId;
                    VisitDeclarations(child, child as CArchetypeRoot ?? scope,
                        childId is null ? attributePath : attributePath.Predicate(childId));
                }
            }
        }
    }

    private static string? NodeId(object? value) => (value as Locatable)?.ArchetypeNodeId;

    private static bool Conforms(object value, RmTypeInfo? type, PreparedRmType expected, CObject constraint)
    {
        if (type is null)
        {
            return ConstraintValue.IsScalarType(value, expected.ScalarName, constraint);
        }

        return expected.Accepts(type) || (value is DvInterval<DvOrdered> interval
            && expected.Registered is { RmGenericName: "DV_INTERVAL" } closure
            && (interval.Lower is not null || interval.Upper is not null)
            && FitsIntervalBound(interval.Lower, closure.FindAttribute("lower")!)
            && FitsIntervalBound(interval.Upper, closure.FindAttribute("upper")!));
    }

    // The builder and canonical reader can both materialize the broad CLR interval closure.
    private static bool FitsIntervalBound(DvOrdered? bound, RmAttributeInfo expected) =>
        bound is null || (RmTypeRegistry.TryGetByClrType(bound.GetType(), out var type) && RmTypeConformance.ConformsTo(type, expected.RmTypeName));

    private static bool MatchesType(object value, RmTypeInfo? type, TemplateNode node) =>
        Conforms(value, type, node.Effective.ValidationType, node.Effective)
        && (ReferenceEquals(node.UseSite, node.Effective) || Conforms(value, type, node.UseSite.ValidationType, node.Effective));

#pragma warning disable CA1064 // Internal unwind caught by Validate and converted to a finding.
    private sealed class WorkBudgetExceededException(DiagnosticPath path) : Exception
    {
        public DiagnosticPath Path { get; } = path;
    }

    private sealed class DiagnosticLimitException : Exception;
#pragma warning restore CA1064

    // A candidate or attribute visit emits a bounded number of descriptors; all such visits share
    // the walk's work limit. A Match retains only its current candidate and its closest failure.
    private class Findings
    {
        protected List<(DiagnosticPath Path, string Code, DiagnosticText Message)> Items { get; } = [];

        public int Count => Items.Count;

        public virtual void Add(DiagnosticPath path, string code, DiagnosticText message) => Items.Add((path, code, message));

        public bool ContainsPath(DiagnosticPath path, Action<long> spendWork) =>
            Items.Exists(item => path.SameLocation(item.Path, spendWork));

        public void Adopt(Findings branch, CancellationToken cancellationToken)
        {
            foreach (var (path, code, message) in branch.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Add(path, code, message);
            }
        }
    }

    private sealed class ReportedFindings(DiagnosticBudget budget) : Findings
    {
        private TemplateValidationLimitReason _terminalReason;

        public override void Add(DiagnosticPath path, string code, DiagnosticText message)
        {
            if (!budget.TrySpend(path.Length + code.Length + message.Length))
            {
                throw new DiagnosticLimitException();
            }

            base.Add(path, code, message);
        }

        public void Truncate()
        {
            base.Add(DiagnosticPath.Root, DiagnosticBudget.Code, DiagnosticBudget.Truncated);
            _terminalReason = TemplateValidationLimitReason.DiagnosticBudgetExceeded;
        }

        public void ReplaceWithWorkLimit(DiagnosticPath path)
        {
            const string code = "unsupported-constraint";
            const string message = "The template validation work budget was exceeded.";
            Items.Clear();
            base.Add(budget.FitsAsOnlyFinding(path.Length + code.Length + message.Length) ? path : DiagnosticPath.Root, code, message);
            _terminalReason = TemplateValidationLimitReason.WorkBudgetExceeded;
        }

        public IReadOnlyList<TemplateValidationIssue> Result(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = new TemplateValidationIssue[Count];
            for (int i = 0; i < result.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (path, code, message) = Items[i];
                result[i] = new TemplateValidationIssue(DiagnosticBudget.RenderReserved(path), code, DiagnosticBudget.RenderReserved(message))
                {
                    LimitReason = i == result.Length - 1 ? _terminalReason : TemplateValidationLimitReason.None,
                };
            }

            return Array.AsReadOnly(result);
        }
    }

    private sealed class Walk(
        string templateId, TemplateValidationOptions options, TemplateValidationWorkBudget? sharedBudget, Action<string>? observeOptText,
        CancellationToken cancellationToken)
    {
        private const int MaxDepth = 256;
        private readonly HashSet<object> _active = new(ReferenceEqualityComparer.Instance);
        private readonly TemplateValidationWorkBudget _patternBudget =
            sharedBudget ?? new TemplateValidationWorkBudget(options.MaxWorkUnits, options.PatternClock);
        private int _remainingWork = options.MaxWorkUnits;

        public void Visit(
            object value, TemplateNode node, DiagnosticPath path, Findings issues, bool acceptPatternText = false)
        {
            RmTypeRegistry.TryGetByClrType(value.GetType(), out var type);
            if (!MatchesType(value, type, node))
            {
                issues.Add(path, "rm-type", $"The value does not conform to {node.Effective.RmTypeName}.");
                return;
            }

            if (!MatchesId(value, node, path))
            {
                issues.Add(path.Child("archetype_node_id"), "node-id", "The node id does not match the OPT constraint.");
                return;
            }

            if (type is null)
            {
                CheckValue(value, node, path, issues, acceptPatternText);
                return;
            }

            if (_active.Count >= MaxDepth)
            {
                issues.Add(path, "depth-limit", "The constrained graph exceeds the maximum validation depth.");
                return;
            }

            if (!_active.Add(value))
            {
                issues.Add(path, "cycle", "The constrained graph contains a cycle.");
                return;
            }

            try
            {
                if (node.Effective is CArchetypeRoot root && value is Locatable locatable)
                {
                    CheckDetails(locatable, root.ArchetypeId, path == DiagnosticPath.Root ? templateId : root.TemplateId, path, issues);
                }

                CheckValue(value, node, path, issues);
                foreach (var attribute in node.Effective.Children)
                {
                    var attributePath = path.Child(attribute.RmAttributeName);
                    SpendWork(attributePath, 1);
                    CheckAttribute(value, type, node, attribute, attributePath, issues);
                }

                if (value is DvDate or DvDateTime or DvTime or DvDuration)
                {
                    var lexicalPath = path.Child("value");
                    if (!ConstraintValue.HasValidTemporalValue(value, units => SpendWork(lexicalPath, units)))
                    {
                        // The duplicate-finding scan reads every finding this branch holds so far.
                        SpendWork(lexicalPath, issues.Count);
                        if (!issues.ContainsPath(lexicalPath, units => SpendWork(lexicalPath, units)))
                        {
                            issues.Add(lexicalPath, "temporal", "The RM value is not valid ISO 8601 text.");
                        }
                    }
                }
            }
            finally
            {
                _active.Remove(value);
            }
        }

        private void CheckValue(
            object value, TemplateNode node, DiagnosticPath path, Findings issues, bool acceptPatternText = false)
        {
            try
            {
                if (node.Effective is ArchetypeSlot slot)
                {
                    CheckSlot(value, slot, path, issues);
                    return;
                }

                if (ConstraintValue.Check(value, node.Effective, units => SpendWork(path, units),
                    acceptPatternText, observeOptText, options, _patternBudget, cancellationToken) is { } failure)
                {
                    issues.Add(path, failure.Code, DiagnosticText.FromProse(failure.Message));
                }
            }
            catch (TemplateValidationWorkBudget.PatternLimitExceededException)
            {
                throw new WorkBudgetExceededException(path);
            }
        }

        private bool MatchesId(object value, TemplateNode node, DiagnosticPath path) =>
            node.Effective is ArchetypeSlot || node.NodeId is null || value is not Locatable locatable
            || TextWork.EqualsOrdinal(locatable.ArchetypeNodeId, node.NodeId, units => SpendWork(path, units));

        private string? PathId(object value, DiagnosticPath path)
        {
            if (NodeId(value) is not { } id)
            {
                return null;
            }

            SpendWork(path, TextWork.Units(id));
            return OperationalTemplate.IsNodeId(id) ? id : null;
        }

        private string? SlotClass(string id, DiagnosticPath path)
        {
            SpendWork(path, TextWork.Units(id));
            return OperationalTemplate.ArchetypeClass(id);
        }

        private void CheckDetails(Locatable value, string archetypeId, string? expectedTemplateId, DiagnosticPath path, Findings issues)
        {
            var detailsPath = path.Child("archetype_details");
            if (value.ArchetypeDetails is not { } details)
            {
                issues.Add(detailsPath, "archetype-details", "An archetype root requires archetype details.");
                return;
            }

            if (!TextWork.EqualsOrdinal(details.ArchetypeId?.Value, archetypeId, units => SpendWork(detailsPath, units)))
            {
                issues.Add(detailsPath.Child("archetype_id"), "archetype-id", "The archetype details do not identify the expected archetype.");
            }

            if (expectedTemplateId is not null
                && !TextWork.EqualsOrdinal(details.TemplateId?.Value, expectedTemplateId, units => SpendWork(detailsPath, units)))
            {
                issues.Add(detailsPath.Child("template_id"), "template-id", "The template id does not match the OPT.");
            }

            SpendWork(detailsPath, TextWork.Units(details.RmVersion));
            if (string.IsNullOrWhiteSpace(details.RmVersion))
            {
                issues.Add(detailsPath.Child("rm_version"), "archetype-details", "Archetype details must contain an RM version.");
            }
        }

        private void CheckSlot(object value, ArchetypeSlot slot, DiagnosticPath path, Findings issues)
        {
            if (value is not Locatable locatable || NodeId(value) is not { } id || SlotClass(id, path) is not { } rmClass)
            {
                issues.Add(path, "slot", "An archetype slot requires a locatable with an archetype id.");
                return;
            }

            // Slot type matching already checks RM conformance; the id names the concrete class without generic arguments.
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var type)
                || !TextWork.EqualsOrdinal(rmClass, type.RmGenericName, units => SpendWork(path, units)))
            {
                issues.Add(path, "slot", "The archetype id RM class does not match the runtime RM type.");
                return;
            }

            CheckDetails(locatable, id, expectedTemplateId: null, path, issues);
            if (ConstraintValue.CheckSlot(slot, id, units => SpendWork(path, units),
                observeOptText, _patternBudget, cancellationToken) is { } failure)
            {
                issues.Add(path, failure.Code, DiagnosticText.FromProse(failure.Message));
            }
        }

        private void CheckAttribute(object owner, RmTypeInfo type, TemplateNode node, CAttribute attribute, DiagnosticPath path, Findings issues)
        {
            // A stored attribute wins: a subtype can store what its ancestor computes.
            var name = attribute.ValidationName;
            var member = name is null ? null : type.FindAttribute(name);
            var proportion = member is null && name == "is_integral" ? owner as DvProportion : null;
            if (member is null && proportion is null)
            {
                if (name is not null && RmFunctionCatalog.Contains(type, name))
                {
                    issues.Add(path, "unsupported-rm-function", "Constraints on this RM function are not supported.");
                }
                else
                {
                    issues.Add(path, "unknown-attribute", $"No such RM attribute exists on {type.RmName}.");
                }

                return;
            }

            if (attribute.MatchNegated is true)
            {
                issues.Add(path, "unsupported-constraint", "Negated attribute matching is not supported.");
                return;
            }

            var value = proportion is null ? member!.Get(owner) : IsIntegral(proportion);
            if (proportion is not null && value is null)
            {
                issues.Add(path, "rm-invariant", "The proportion kind or precision requires a whole numerator and denominator.");
                return;
            }

            if (!ConstraintValue.InRange(value is null ? 0 : 1, attribute.Existence))
            {
                issues.Add(path, "existence", value is null ? "The OPT requires this attribute." : "The OPT does not allow this attribute.");
                return;
            }

            if (value is null)
            {
                return;
            }

            var descent = TemplateConstraintResolver.Children(node, attribute, units => SpendWork(path, units), observeOptText);
            if (descent.Issue is not null)
            {
                // Template preflight already reports this failure at the declaration.
                return;
            }

            // The RM determines the actual shape. Some OPTs describe lists using C_SINGLE_ATTRIBUTE.
            if (member is not { IsContainer: true })
            {
                if (attribute.IsMultiple)
                {
                    issues.Add(path, "cardinality", "The OPT declares a collection for a scalar RM attribute.");
                }
                else if (descent.Nodes.Count != 0)
                {
                    var valuePath = PathId(value, path) is { } id ? path.Predicate(id) : path;
                    Match(value, descent.Nodes, valuePath, single: true, issues,
                        acceptPatternText: owner is Activity && name == "action_archetype_id");
                }

                return;
            }

            if (value is IList list)
            {
                CheckCollection(list, attribute.Cardinality, descent.Nodes, path, issues);
                return;
            }

            issues.Add(path, "unsupported-constraint", "OPT constraints on keyed RM containers are not supported.");
        }

        /// <summary>
        /// Evaluates RM 1.1.0 <c>DV_PROPORTION.is_integral</c>, or returns <see langword="null"/> when the kind or
        /// precision requires whole operands and they are not.
        /// </summary>
        private static bool? IsIntegral(DvProportion proportion)
        {
            var whole = double.IsInteger(proportion.Numerator) && double.IsInteger(proportion.Denominator);
            if (proportion.Type is (int)ProportionKind.PkFraction or (int)ProportionKind.PkIntegerFraction || proportion.Precision is 0)
            {
                return whole ? true : null;
            }

            // Precision -1 means no limit, the same as absent.
            return proportion.Precision is null or -1 && whole;
        }

        private void CheckCollection(
            IList list,
            Cardinality? cardinality,
            IReadOnlyList<TemplateNode> nodes,
            DiagnosticPath path,
            Findings issues)
        {
            var idCounts = new Dictionary<string, (int Total, int Seen)>(new TextWork.KeyComparer(units => SpendWork(path, units)));
            var memberCount = 0;
            foreach (var item in list)
            {
                SpendWork(path, 1);
                if (item is not null)
                {
                    memberCount++;
                }

                if (item is not null && PathId(item, path) is { } id)
                {
                    idCounts[id] = (idCounts.GetValueOrDefault(id).Total + 1, 0);
                }
            }

            if (cardinality is not null && !ConstraintValue.InRange(memberCount, cardinality.Interval))
            {
                issues.Add(path, "cardinality", "The collection size is outside the OPT cardinality.");
            }

            var candidates = new List<List<int>>();
            var allMembersMatched = true;
            var unique = cardinality?.IsUnique is true ? new RmUniqueness(units => SpendWork(path, units)) : null;
            var ordinal = 0;
            for (var i = 0; i < list.Count; i++)
            {
                SpendWork(path, 1);
                var item = list[i];
                if (item is null)
                {
                    issues.Add(path.Position(i + 1), "null-member", "A collection member must not be null.");
                    continue;
                }

                DiagnosticPath itemPath;
                if (PathId(item, path) is { } id)
                {
                    var (total, seen) = idCounts[id];
                    itemPath = path.Predicate(id);
                    if (total > 1)
                    {
                        itemPath = itemPath.Position(seen + 1);
                    }
                    idCounts[id] = (total, seen + 1);
                }
                else
                {
                    itemPath = path.Position(ordinal + 1);
                }

                ordinal++;
                if (unique is not null)
                {
                    switch (unique.Add(item))
                    {
                        case false:
                            issues.Add(itemPath, "cardinality", "The collection does not permit duplicate members.");
                            break;
                        case null:
                            issues.Add(path, "unsupported-constraint", "RM uniqueness could not be established within the comparison limits.");
                            unique = null;
                            break;
                    }
                }

                if (nodes.Count != 0)
                {
                    var matches = Match(item, nodes, itemPath, single: false, issues);
                    candidates.Add(matches);
                    allMembersMatched &= matches.Count != 0;
                }
            }

            if (nodes.Count != 0 && allMembersMatched
                && !OccurrenceAssignment.IsFeasible(candidates, nodes, units => SpendWork(path, units)))
            {
                issues.Add(path, "occurrences", "No assignment of collection members satisfies the OPT occurrence bounds.");
            }
        }

        private List<int> Match(
            object value, IReadOnlyList<TemplateNode> nodes, DiagnosticPath path, bool single, Findings issues,
            bool acceptPatternText = false)
        {
            RmTypeRegistry.TryGetByClrType(value.GetType(), out var type);
            List<int> matches = [];
            Findings? closest = null;
            var typeMatched = false;
            var idMatched = false;
            for (var i = 0; i < nodes.Count; i++)
            {
                SpendWork(path, 1);
                var node = nodes[i];
                if (!MatchesType(value, type, node))
                {
                    continue;
                }

                typeMatched = true;
                if (!MatchesId(value, node, path))
                {
                    continue;
                }

                idMatched = true;
                if (single && !ConstraintValue.InRange(1, node.Occurrences))
                {
                    continue;
                }

                var branch = new Findings();
                Visit(value, node, path, branch, acceptPatternText);
                if (branch.Count == 0)
                {
                    matches.Add(i);
                    if (single)
                    {
                        return matches;
                    }

                    closest = null;
                }
                else if (matches.Count == 0 && (closest is null || branch.Count < closest.Count))
                {
                    closest = branch;
                }
            }

            if (matches.Count == 0)
            {
                if (closest is not null)
                {
                    issues.Adopt(closest, cancellationToken);
                }
                else
                {
                    if (!typeMatched)
                    {
                        issues.Add(path, "rm-type", "The RM type does not match any permitted alternative.");
                    }
                    else if (!idMatched)
                    {
                        issues.Add(path.Child("archetype_node_id"), "node-id", "The node id does not match any permitted alternative.");
                    }
                    else
                    {
                        issues.Add(path, "occurrences", "No matching alternative permits this occurrence.");
                    }
                }
            }

            return matches;
        }

        public void SpendWork(DiagnosticPath path, long units)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (units > _remainingWork || sharedBudget?.TrySpend(units) is false)
            {
                // Unwind the whole walk so incomplete work cannot be mistaken for a match.
                throw new WorkBudgetExceededException(path);
            }

            _remainingWork -= (int)units;
        }
    }
}
