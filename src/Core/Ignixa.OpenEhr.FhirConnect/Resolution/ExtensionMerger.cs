// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Merges extensions into a model's mappings for one context. Extensions apply in the given order and each
/// extension mapping in file order, every change seeing the result of the earlier ones. The model's own tree
/// is never changed: changed mappings and their ancestors are copied.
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
        var mappings = model.Mappings;
        var count = MappingTree.All(mappings).Count();
        var failed = false;
        foreach (var extension in extensions)
        {
            foreach (var change in extension.Mappings)
            {
                var method = change.Extension ?? throw new UnreachableException($"extension mapping '{change.Name}' has no method; extension files are checked when read");
                ImmutableArray<TreeStep> target = [];
                if (method != ExtensionMethod.Add)
                {
                    var (key, targetName) = method == ExtensionMethod.Append ? ("appendTo", change.AppendTo!) : ("name", change.Name);
                    var targets = MappingTree.FindTargets(mappings, targetName);
                    if (targets.Count != 1)
                    {
                        failed = true;
                        issues.Add(TargetIssue(contextName, model, extension, change, key, targetName, targets, mappings));
                        continue;
                    }

                    target = targets[0];
                }

                var (depth, newCount) = Growth(mappings, count, method, change, target);
                if (depth > options.MaxDepth || newCount > options.MaxNodes)
                {
                    issues.Add(LimitIssue(contextName, model, extension, change, depth, newCount));
                    return null;
                }

                mappings = method == ExtensionMethod.Add
                    ? Add(mappings, change)
                    : MappingTree.Replace(mappings, target, existing => method == ExtensionMethod.Append ? Append(existing, change) : Overwrite(existing, change), origins);
                count = newCount;
            }
        }

        return failed ? null : mappings;
    }

    /// <summary>
    /// The depth of the deepest mapping the change places (top level is 1) and the mapping count after it. The rest of
    /// the tree is unchanged and already within the limits.
    /// </summary>
    private static (int Depth, int Count) Growth(IReadOnlyList<Mapping> mappings, int count, ExtensionMethod method, Mapping change, ImmutableArray<TreeStep> target) =>
        method switch
        {
            ExtensionMethod.Add => (MappingTree.Depth(change), count + MappingTree.Size(change)),
            ExtensionMethod.Append => (
                target.Length + change.FollowedBy.Max(MappingTree.Depth),
                count + change.FollowedBy.Sum(MappingTree.Size)),
            _ => (
                target.Length - 1 + MappingTree.Depth(change),
                count - MappingTree.Size(MappingTree.At(mappings, target)) + MappingTree.Size(change)),
        };

    private FhirConnectIssue LimitIssue(string contextName, ModelDocument model, ModelDocument extension, Mapping change, int depth, int count)
    {
        var subject = $"context '{contextName}': mapping '{MessageText.Excerpt(change.Name)}' of extension '{extension.Metadata.Name}'";
        var message = depth > options.MaxDepth
            ? $"{subject} would nest model '{model.Metadata.Name}' {depth} mappings deep, over the MaxDepth limit of {options.MaxDepth}"
            : $"{subject} would give model '{model.Metadata.Name}' {count} mappings, over the MaxNodes limit of {options.MaxNodes}";
        return origins.Fatal(change, null, FhirConnectIssueCodes.ExtensionMerge, message + "; nothing more is merged into this model");
    }

    private IReadOnlyList<Mapping> Add(IReadOnlyList<Mapping> mappings, Mapping change)
    {
        var added = change with { Extension = null };
        origins.Derive(change, added);
        return [.. mappings, added];
    }

    private Mapping Append(Mapping target, Mapping change)
    {
        var appended = target with { FollowedBy = [.. target.FollowedBy, .. change.FollowedBy] };
        origins.Derive(target, appended);
        return appended;
    }

    /// <summary>The replacement keeps the target's own name, so a dotted overwrite name does not rename the mapping.</summary>
    private Mapping Overwrite(Mapping target, Mapping change)
    {
        var replacement = change with { Name = target.Name, Extension = null };
        origins.Derive(change, replacement);
        return replacement;
    }

    private FhirConnectIssue TargetIssue(
        string contextName,
        ModelDocument model,
        ModelDocument extension,
        Mapping change,
        string key,
        string targetName,
        IReadOnlyList<ImmutableArray<TreeStep>> targets,
        IReadOnlyList<Mapping> mappings)
    {
        var subject = $"context '{contextName}': {key} '{MessageText.Excerpt(targetName)}' of extension '{extension.Metadata.Name}'";
        var message = targets.Count == 0
            ? $"{subject} matches no mapping of model '{model.Metadata.Name}'"
            : $"{subject} is ambiguous in model '{model.Metadata.Name}': it matches "
                + string.Join(", ", targets.Select(path => MappingTree.DottedName(mappings, path)))
                + "; name the target by its dotted path";
        return origins.Fatal(change, key, FhirConnectIssueCodes.ExtensionMerge, message);
    }
}
