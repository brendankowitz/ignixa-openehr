// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Resolution;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// The FHIR Connect mappings that loaded: accepted model and extension files, and the contexts that resolved
/// completely. Immutable once loaded, so it may be read from several threads.
/// </summary>
public sealed class FhirConnectRepository
{
    private readonly ImmutableDictionary<string, ImmutableArray<ResolvedContext>> _rootContextsByTemplateId;

    internal FhirConnectRepository(
        ImmutableSortedDictionary<string, ModelDocument> models,
        ImmutableSortedDictionary<string, ModelDocument> extensions,
        ImmutableSortedDictionary<string, ResolvedContext> contexts)
    {
        Models = models;
        Extensions = extensions;
        Contexts = contexts;
        _rootContextsByTemplateId = contexts.Values
            .Where(context => context.Document.Scope == ContextScope.Root && context.Document.Template.Id is not null)
            .GroupBy(context => context.Document.Template.Id!, StringComparer.Ordinal)
            .ToImmutableDictionary(group => group.Key, group => group.ToImmutableArray(), StringComparer.Ordinal);
    }

    /// <summary>Gets the accepted <c>type: model</c> files by <c>metadata.name</c>.</summary>
    public IReadOnlyDictionary<string, ModelDocument> Models { get; }

    /// <summary>Gets the accepted <c>type: extension</c> files by <c>metadata.name</c>.</summary>
    public IReadOnlyDictionary<string, ModelDocument> Extensions { get; }

    /// <summary>Gets every fully resolved context, root and sub, by <c>metadata.name</c>.</summary>
    public IReadOnlyDictionary<string, ResolvedContext> Contexts { get; }

    /// <summary>
    /// Gets the <see cref="FhirConnectLoadOptions.MaxDepth"/> of the load, which also caps how deep the engine nests
    /// mapping frames: slots can re-enter models, so data nesting, not the files, bounds that walk.
    /// </summary>
    internal int MaxDepth { get; init; } = new FhirConnectLoadOptions().MaxDepth;

    /// <summary>Loads FHIR Connect files from memory. Every file is read on its own, then contexts are resolved.</summary>
    /// <remarks>One load reads its files sequentially. Loads may run on several threads; schema evaluation is serialized between them.</remarks>
    /// <param name="sources">The files, in the order their issues are reported.</param>
    /// <param name="options">Resource limits; the defaults when null.</param>
    public static FhirConnectLoadResult Load(IEnumerable<FhirConnectSource> sources, FhirConnectLoadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var limits = options ?? new FhirConnectLoadOptions();
        return Resolve(sources.Select(source =>
        {
            ArgumentNullException.ThrowIfNull(source, nameof(sources));
            return (source.Path, FhirConnectDocumentReader.Read(source, limits));
        }), limits);
    }

    /// <summary>
    /// Loads every <c>*.yml</c> and <c>*.yaml</c> file (extension matched case-insensitively) under <paramref name="path"/>,
    /// recursively, in ordinal order of their paths relative to <paramref name="path"/> written with <c>/</c>, which is
    /// also the path used in issues. A file larger than <see cref="FhirConnectLoadOptions.MaxFileBytes"/> on disk is reported
    /// without being read, and reading stops once a file passes that limit (a symlink or a growing file). The root may be
    /// a link, resolved once; below it no link is followed, and each link is reported (<see cref="FhirConnectIssueCodes.UnsupportedPath"/>).
    /// More than <see cref="FhirConnectLoadOptions.MaxFiles"/> files, or more than that many links (counted separately),
    /// loads nothing and returns one fatal issue whose file is <paramref name="path"/>. Files are read sequentially.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException"><paramref name="path"/> does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="path"/> itself cannot be listed (a child directory that cannot be listed is reported instead).</exception>
    public static FhirConnectLoadResult LoadDirectory(string path, FhirConnectLoadOptions? options = null) => LoadDirectory(path, options, enumerate: null);

    /// <summary><see cref="LoadDirectory(string, FhirConnectLoadOptions?)"/> with the directory listing injectable, for failures the OS cannot be made to produce deterministically.</summary>
    internal static FhirConnectLoadResult LoadDirectory(string path, FhirConnectLoadOptions? options, Func<DirectoryInfo, IEnumerable<FileSystemInfo>>? enumerate)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var limits = options ?? new FhirConnectLoadOptions();
        var (root, files, overflow) = DirectoryReader.List(path, limits.MaxFiles, enumerate);
        if (files is null)
        {
            var tooMany = new FhirConnectIssue(
                FhirConnectIssueSeverity.Fatal,
                FhirConnectIssueCodes.YamlLimit,
                $"the directory holds {overflow}; nothing was loaded",
                path,
                1,
                1,
                string.Empty)
            {
                Category = FhirConnectIssueCategory.Configuration,
            };
            return Resolve([], limits) with { Issues = [tooMany] };
        }

        return Resolve(files.Select(entry => (entry.Path, DirectoryReader.Read(root, entry, limits))), limits);
    }

    /// <summary>Gets a resolved context by <c>metadata.name</c>.</summary>
    public bool TryGetContext(string name, [NotNullWhen(true)] out ResolvedContext? context)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Contexts.TryGetValue(name, out context);
    }

    /// <summary>Gets every resolved root context (never a <c>scope: sub</c> one) mapping <paramref name="templateId"/>, ordered by name.</summary>
    public IReadOnlyList<ResolvedContext> FindRootContextsByTemplateId(string templateId)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        return _rootContextsByTemplateId.TryGetValue(templateId, out var contexts) ? contexts : [];
    }

    /// <summary>
    /// Gets the one resolved root context mapping <paramref name="templateId"/>. When several do, none is chosen and
    /// <paramref name="ambiguity"/> names them all.
    /// </summary>
    /// <returns>True when exactly one root context maps the template.</returns>
    public bool TryGetRootContextByTemplateId(string templateId, [NotNullWhen(true)] out ResolvedContext? context, out FhirConnectIssue? ambiguity)
    {
        var contexts = FindRootContextsByTemplateId(templateId);
        context = contexts.Count == 1 ? contexts[0] : null;
        ambiguity = contexts.Count > 1
            ? contexts[0].File.Fatal(
                FhirConnectIssueCodes.AmbiguousTemplate,
                "/context/template/id",
                $"template id '{MessageText.Excerpt(templateId)}' is mapped by {contexts.Count} root contexts, so none is chosen: "
                    + string.Join(", ", contexts.Select(c => $"'{c.Name}' ({c.File.Path})")))
            : null;
        return context is not null;
    }

    private static FhirConnectLoadResult Resolve(IEnumerable<(string Path, DocumentReadResult Read)> reads, FhirConnectLoadOptions limits)
    {
        var issues = new List<FhirConnectIssue>();
        var registry = DocumentRegistry.Build(reads, issues);
        var contexts = new ContextResolver(registry, limits).ResolveAll(issues);
        var documents = registry.Models.Values.Select(registered => registered.Document).ToList();
        var repository = new FhirConnectRepository(
            documents.Where(d => d.Kind == FhirConnectDocumentKind.Model).ToImmutableSortedDictionary(d => d.Metadata.Name, d => d, StringComparer.Ordinal),
            documents.Where(d => d.Kind == FhirConnectDocumentKind.Extension).ToImmutableSortedDictionary(d => d.Metadata.Name, d => d, StringComparer.Ordinal),
            contexts)
        {
            MaxDepth = limits.MaxDepth,
        };
        // Every load issue is about the mapping files (F130).
        return new FhirConnectLoadResult(repository, [.. issues.Select(issue => issue with { Category = FhirConnectIssueCategory.Configuration })]);
    }
}
