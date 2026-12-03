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
internal sealed class ExtensionMerger(MappingOrigins origins)
{
    /// <summary>Returns the merged mappings, or null after adding an issue for every change whose target is missing or ambiguous.</summary>
    public IReadOnlyList<Mapping>? Merge(string contextName, ModelDocument model, IReadOnlyList<ModelDocument> extensions, List<FhirConnectIssue> issues)
    {
        var mappings = model.Mappings;
        var failed = false;
        foreach (var extension in extensions)
        {
            foreach (var change in extension.Mappings)
            {
                var method = change.Extension ?? throw new UnreachableException($"extension mapping '{change.Name}' has no method; extension files are checked when read");
                if (method == ExtensionMethod.Add)
                {
                    mappings = Add(mappings, change);
                    continue;
                }

                var (key, targetName) = method == ExtensionMethod.Append ? ("appendTo", change.AppendTo!) : ("name", change.Name);
                var targets = MappingTree.FindTargets(mappings, targetName);
                if (targets.Count != 1)
                {
                    failed = true;
                    issues.Add(TargetIssue(contextName, model, extension, change, key, targetName, targets, mappings));
                    continue;
                }

                mappings = MappingTree.Replace(mappings, targets[0], target => method == ExtensionMethod.Append ? Append(target, change) : Overwrite(target, change), origins);
            }
        }

        return failed ? null : mappings;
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
