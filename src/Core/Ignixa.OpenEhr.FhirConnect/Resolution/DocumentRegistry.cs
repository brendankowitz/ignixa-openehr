// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// The accepted documents by <c>metadata.name</c>, in two namespaces: models with extensions, and contexts. A name
/// declared by more than one accepted file is fatal for each of them and usable by none. Names that are not usable
/// (declared only by rejected files, or duplicated) are remembered so a context depending on one is reported as
/// depending on a rejected document rather than on a missing one.
/// </summary>
internal sealed class DocumentRegistry
{
    private DocumentRegistry(
        Dictionary<string, Registered<ModelDocument>> models,
        Dictionary<string, Registered<ContextDocument>> contexts,
        Dictionary<string, SortedSet<string>> unusableModels,
        Dictionary<string, SortedSet<string>> unusableContexts,
        MappingOrigins origins)
    {
        Models = models;
        Contexts = contexts;
        UnusableModels = unusableModels;
        UnusableContexts = unusableContexts;
        Origins = origins;
    }

    /// <summary>Gets the usable model and extension documents by name.</summary>
    public IReadOnlyDictionary<string, Registered<ModelDocument>> Models { get; }

    /// <summary>Gets the usable context documents by name.</summary>
    public IReadOnlyDictionary<string, Registered<ContextDocument>> Contexts { get; }

    /// <summary>Gets, for each unusable model or extension name, the files that declare it.</summary>
    public IReadOnlyDictionary<string, SortedSet<string>> UnusableModels { get; }

    /// <summary>Gets, for each unusable context name, the files that declare it.</summary>
    public IReadOnlyDictionary<string, SortedSet<string>> UnusableContexts { get; }

    /// <summary>Gets the origin of every mapping of the usable models and extensions.</summary>
    public MappingOrigins Origins { get; }

    /// <summary>Registers every read file, adding each file's issues (in order) and then the duplicate-name issues to <paramref name="issues"/>.</summary>
    public static DocumentRegistry Build(IEnumerable<(string Path, DocumentReadResult Read)> reads, List<FhirConnectIssue> issues)
    {
        var accepted = new List<(FhirConnectDocument Document, SourceFile File)>();
        var unusableModels = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var unusableContexts = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var (path, read) in reads)
        {
            issues.AddRange(read.Issues);
            if (read.Document is { } document)
            {
                accepted.Add((document, new SourceFile(path, read.Positions!)));
            }
            else if (read.Declared is { } declared)
            {
                Add(declared.Kind == FhirConnectDocumentKind.Context ? unusableContexts : unusableModels, declared.Name, path);
            }
        }

        var models = new Dictionary<string, Registered<ModelDocument>>(StringComparer.Ordinal);
        var contexts = new Dictionary<string, Registered<ContextDocument>>(StringComparer.Ordinal);
        var origins = new MappingOrigins();
        foreach (var group in accepted.GroupBy(a => (IsContext: a.Document is ContextDocument, a.Document.Metadata.Name)))
        {
            if (group.Count() > 1)
            {
                Add(group.Key.IsContext ? unusableContexts : unusableModels, group.Key.Name, [.. group.Select(a => a.File.Path)]);
                continue;
            }

            var (document, file) = group.Single();
            if (document is ModelDocument model)
            {
                models.Add(model.Metadata.Name, new Registered<ModelDocument>(model, file));
                origins.Register(file, model.Mappings);
            }
            else
            {
                contexts.Add(document.Metadata.Name, new Registered<ContextDocument>((ContextDocument)document, file));
            }
        }

        // Duplicate issues follow the load order of the files, after every file's own issues.
        foreach (var (document, file) in accepted)
        {
            var isContext = document is ContextDocument;
            var name = document.Metadata.Name;
            var registered = isContext ? contexts.ContainsKey(name) : models.ContainsKey(name);
            if (!registered)
            {
                var others = (isContext ? unusableContexts : unusableModels)[name].Where(other => other != file.Path);
                issues.Add(file.Fatal(
                    FhirConnectIssueCodes.DuplicateName,
                    "/metadata/name",
                    $"the name '{MessageText.Excerpt(name)}' is also declared by {string.Join(", ", others)}; none of these files is used"));
            }
        }

        // A name rejected in one file but accepted once elsewhere stays usable.
        foreach (var name in models.Keys)
        {
            unusableModels.Remove(name);
        }

        foreach (var name in contexts.Keys)
        {
            unusableContexts.Remove(name);
        }

        return new DocumentRegistry(models, contexts, unusableModels, unusableContexts, origins);
    }

    private static void Add(Dictionary<string, SortedSet<string>> names, string name, params IEnumerable<string> files)
    {
        if (!names.TryGetValue(name, out var set))
        {
            set = new SortedSet<string>(StringComparer.Ordinal);
            names.Add(name, set);
        }

        set.UnionWith(files);
    }
}
