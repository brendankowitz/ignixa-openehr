// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Stages template-bound writes and builds a typed openEHR composition without guessing clinical values.</summary>
/// <remarks>Not thread-safe. Each finalization plans and builds an independent graph from the staged requests.</remarks>
public sealed class CompositionBuilder
{
    private readonly OperationalTemplate _template;
    private readonly ConstructionContext _context;
    private readonly HashSet<OccurrenceHandle> _handles = [];
    private readonly List<ConstructionRequest> _requests = [];
    private readonly List<BuildIssue> _issues = [];

    public CompositionBuilder(OperationalTemplate template, ConstructionContext context)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(context);
        _template = template;
        _context = context;
    }

    /// <summary>
    /// Stages an absolute template path. A choice of RM type can stay pending until an assignment supplies a hint.
    /// </summary>
    public OccurrenceHandle Bind(ArchetypePath path, OccurrenceKey? occurrenceKey = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var handle = new OccurrenceHandle(path, occurrenceKey);
        _handles.Add(handle);
        _requests.Add(new ConstructionRequest(_requests.Count, handle, null, null, null));
        return handle;
    }

    /// <summary>
    /// Stages a relative downward write. A concrete RM type hint resolves one pending choice on the route,
    /// potentially above the handle. Neither the value nor the remaining path selects a branch.
    /// Keep mutable RM inputs unchanged during finalization; they are copied into the result.
    /// </summary>
    public void SetValue(OccurrenceHandle handle, ArchetypePath relativePath, object? value, string? rmTypeHint = null)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(relativePath);
        var path = relativePath.IsAbsolute ? relativePath.Text : Join(handle.Path.Text, relativePath.Text);
        if (!_handles.Contains(handle))
        {
            _issues.Add(new BuildIssue(path, "The occurrence handle belongs to another builder."));
        }
        else if (relativePath.IsAbsolute || relativePath.Segments.Any(s => s.IsParent))
        {
            _issues.Add(new BuildIssue(path, "A write must be relative and cannot contain a parent step."));
        }
        else
        {
            _requests.Add(new ConstructionRequest(_requests.Count, handle, relativePath, value, rmTypeHint));
        }
    }

    /// <summary>Resolves the staged paths, constructs a fresh graph, and returns it only if validation succeeds.</summary>
    public BuildResult Finalize() => new CompositionPlan(_template, _context, _issues).Build(_requests);

    internal static string Join(string owner, string relative) => owner == "/" ? "/" + relative : owner + "/" + relative;
}
