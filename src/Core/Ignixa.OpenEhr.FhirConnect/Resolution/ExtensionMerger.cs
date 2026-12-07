// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Merges extensions into a model's mappings for one context. Extensions apply in the given order and each
/// extension mapping in file order, every change seeing the result of the earlier ones. The work happens on a
/// merge-local <see cref="MergeTree"/>, so each change costs in proportion to what it touches; the model's own
/// records are never changed and unchanged subtrees are reused.
/// </summary>
/// <remarks>
/// The shape of every extension mapping (method present, appendTo and followedBy for append) was checked when
/// its file was read, so here only a target can be missing or ambiguous.
/// </remarks>
internal sealed class ExtensionMerger(MappingOrigins origins, FhirConnectLoadOptions options)
{
    /// <summary>
    /// Returns the merged mappings, or null after adding an issue for every change whose target is missing or ambiguous.
    /// A change that would make the tree deeper than <see cref="FhirConnectLoadOptions.MaxDepth"/> mappings or larger than
    /// <see cref="FhirConnectLoadOptions.MaxNodes"/> mappings is reported and ends the merge of this model, so the
    /// effective tree never exceeds the limits its files were read under (and recursion over it stays bounded).
    /// </summary>
    public IReadOnlyList<Mapping>? Merge(string contextName, ModelDocument model, IReadOnlyList<ModelDocument> extensions, List<FhirConnectIssue> issues)
    {
        var tree = new MergeTree(model.Mappings);
        var failed = false;
        foreach (var extension in extensions)
        {
            foreach (var change in extension.Mappings)
            {
                var method = change.Extension ?? throw new UnreachableException($"extension mapping '{change.Name}' has no method; extension files are checked when read");
                MergeNode? target = null;
                if (method != ExtensionMethod.Add)
                {
                    var (key, targetName) = method == ExtensionMethod.Append ? ("appendTo", change.AppendTo!) : ("name", change.Name);
                    var targets = tree.FindTargets(targetName);
                    if (targets.Count != 1)
                    {
                        failed = true;
                        issues.Add(TargetIssue(contextName, model, extension, change, key, targetName, targets));
                        continue;
                    }

                    target = targets[0];
                }

                var (depth, count) = Growth(tree, method, change, target);
                if (depth > options.MaxDepth || count > options.MaxNodes)
                {
                    issues.Add(LimitIssue(contextName, model, extension, change, depth, count));
                    return null;
                }

                Apply(tree, method, change, target);
            }
        }

        return failed ? null : tree.Freeze(origins);
    }

    /// <summary>
    /// The level of the deepest mapping the change places (top level is 1) and the mapping count after it. The rest of
    /// the tree is unchanged and already within the limits.
    /// </summary>
    private static (int Depth, int Count) Growth(MergeTree tree, ExtensionMethod method, Mapping change, MergeNode? target) =>
        method switch
        {
            ExtensionMethod.Add => (MappingTree.Depth(change), tree.Count + MappingTree.Size(change)),
            ExtensionMethod.Append => (
                target!.Level + change.FollowedBy.Max(MappingTree.Depth),
                tree.Count + change.FollowedBy.Sum(MappingTree.Size)),
            _ => (
                target!.Level - 1 + MappingTree.Depth(change),
                tree.Count - MergeTree.SizeOf(target) + MappingTree.Size(change)),
        };

    private void Apply(MergeTree tree, ExtensionMethod method, Mapping change, MergeNode? target)
    {
        switch (method)
        {
            case ExtensionMethod.Add:
                var added = change with { Extension = null };
                origins.Derive(change, added);
                tree.Add(added);
                break;
            case ExtensionMethod.Append:
                tree.Append(target!, change.FollowedBy);
                break;
            default:
                // The replacement keeps the target's own name, so a dotted overwrite name does not rename the mapping.
                var replacement = change with { Name = target!.Name, Extension = null };
                origins.Derive(change, replacement);
                tree.Replace(target, replacement);
                break;
        }
    }

    private FhirConnectIssue LimitIssue(string contextName, ModelDocument model, ModelDocument extension, Mapping change, int depth, int count)
    {
        var subject = $"context '{contextName}': mapping '{MessageText.Excerpt(change.Name)}' of extension '{extension.Metadata.Name}'";
        var message = depth > options.MaxDepth
            ? $"{subject} would nest model '{model.Metadata.Name}' {depth} mappings deep, over the MaxDepth limit of {options.MaxDepth}"
            : $"{subject} would give model '{model.Metadata.Name}' {count} mappings, over the MaxNodes limit of {options.MaxNodes}";
        return origins.Fatal(change, null, FhirConnectIssueCodes.ExtensionMerge, message + "; nothing more is merged into this model");
    }

    private FhirConnectIssue TargetIssue(
        string contextName,
        ModelDocument model,
        ModelDocument extension,
        Mapping change,
        string key,
        string targetName,
        IReadOnlyList<MergeNode> targets)
    {
        var subject = $"context '{contextName}': {key} '{MessageText.Excerpt(targetName)}' of extension '{extension.Metadata.Name}'";
        var message = targets.Count == 0
            ? $"{subject} matches no mapping of model '{model.Metadata.Name}'"
            : $"{subject} is ambiguous in model '{model.Metadata.Name}': it matches "
                + string.Join(", ", targets.Select(MergeTree.DottedName))
                + "; name the target by its dotted path";
        return origins.Fatal(change, key, FhirConnectIssueCodes.ExtensionMerge, message);
    }
}
