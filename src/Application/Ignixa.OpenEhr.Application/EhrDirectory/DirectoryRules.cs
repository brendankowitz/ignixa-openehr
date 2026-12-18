// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// The rules a directory FOLDER must keep beyond the RM's, shared by every directory write, and the <c>path</c> lookup
/// that relies on them. Every walk is iterative (no recursion), so no FOLDER nesting can exhaust the stack. The diagnostics
/// are fixed sentences at an index path (<c>/folders[1]/items[0]</c>): none quotes a name, id or other value.
/// </summary>
/// <remarks>
/// The RM validator, which runs first, already requires each folder's name to have a value that is not blank, and each
/// item to be an OBJECT_REF with a namespace and a type that are not blank and a well-formed id; what an item refers to is
/// not checked (it may name something outside this server, and a COMPOSITION it names may be deleted later). On top of
/// that, a folder's name contains no <c>/</c>, the sub-folders of one folder have ordinally distinct names, and no entry of
/// a folder's <c>folders</c> or <c>items</c> is missing, so a <c>path</c> of names separated by <c>/</c> names at most one
/// folder. The bounds come from <see cref="DirectoryGuardrailOptions"/>, and every FOLDER's content errors, the RM
/// validator's included, are listed up to <see cref="MaxErrors"/>.
/// </remarks>
internal sealed class DirectoryRules
{
    /// <summary>The most content errors listed for one FOLDER; the rest are summed up in one fixed sentence.</summary>
    public const int MaxErrors = 100;

    private const string FurtherErrors = "/: Further errors are not listed.";

    private readonly int _maxDepth;
    private readonly int _maxItemsPerFolder;
    private readonly int _maxFolders;

    /// <summary>Initializes a new instance of the <see cref="DirectoryRules"/> class with the bounds as they are now.</summary>
    public DirectoryRules(DirectoryGuardrailOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maxDepth = options.MaxDepth;
        _maxItemsPerFolder = options.MaxItemsPerFolder;
        _maxFolders = options.MaxFolders;
    }

    /// <summary>
    /// Checks the bounds of <paramref name="root"/>, the caller's object, before anything copies or serialises it: returns
    /// the fixed sentence of the first bound broken, or null. The walk visits at most the bound's number of folders and
    /// counts sub-folders before it visits them, so its cost is bounded whatever the object holds (a FOLDER that contains
    /// itself included). A missing (null) sub-folder counts as a folder here and is reported by <see cref="CheckStructure"/>.
    /// </summary>
    public string? CheckBounds(Folder root)
    {
        ArgumentNullException.ThrowIfNull(root);
        int folders = 1;
        Stack<(Folder Folder, int Depth)> pending = new([(root, 1)]);
        while (pending.TryPop(out (Folder Folder, int Depth) entry))
        {
            if (entry.Depth > _maxDepth)
            {
                return string.Create(CultureInfo.InvariantCulture, $"/: The directory is nested deeper than {_maxDepth} folders.");
            }

            if (entry.Folder.Items is { } items && items.Count > _maxItemsPerFolder)
            {
                return string.Create(CultureInfo.InvariantCulture, $"/: A folder holds more than {_maxItemsPerFolder} items.");
            }

            if (entry.Folder.Folders is not { } children)
            {
                continue;
            }

            if (children.Count > _maxFolders - folders)
            {
                return string.Create(CultureInfo.InvariantCulture, $"/: The directory holds more than {_maxFolders} folders.");
            }

            folders += children.Count;
            foreach (Folder? child in children)
            {
                if (child is not null)
                {
                    pending.Push((child, entry.Depth + 1));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Adds to <paramref name="errors"/> an error for each directory rule <paramref name="root"/> breaks, each folder's
    /// before its sub-folders'. <paramref name="root"/> is a FOLDER within the bounds that the RM validator accepted.
    /// </summary>
    public static void CheckStructure(Folder root, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(errors);
        Stack<(Folder Folder, string Path)> pending = new([(root, string.Empty)]);
        while (pending.TryPop(out (Folder Folder, string Path) entry) && errors.Count <= MaxErrors)
        {
            if (entry.Folder.Name?.Value is { } name && name.Contains('/', StringComparison.Ordinal))
            {
                errors.Add($"{entry.Path}/name/value: A folder name must not contain '/'.");
            }

            CheckItems(entry.Folder.Items, entry.Path, errors);
            CheckChildren(entry.Folder.Folders, entry.Path, errors, pending);
        }
    }

    /// <summary>
    /// Returns <paramref name="errors"/> when there are at most <see cref="MaxErrors"/>, otherwise the first
    /// <see cref="MaxErrors"/> and one fixed sentence saying that more are not listed.
    /// </summary>
    public static IReadOnlyList<string> Capped(IReadOnlyList<string> errors) =>
        errors.Count > MaxErrors ? [.. errors.Take(MaxErrors), FurtherErrors] : errors;

    /// <summary>
    /// Finds the folder <paramref name="path"/> names in <paramref name="root"/>: null, empty or <c>/</c> is the root;
    /// otherwise the segments between <c>/</c> (one leading and one trailing <c>/</c> are ignored) name a sub-folder each,
    /// by its name's value, compared ordinally. Null when a segment names no sub-folder, or more than one (which the rules
    /// make impossible for a directory written through them). Iterative, and it stops at the first segment that fails.
    /// </summary>
    public static Folder? FindFolder(Folder root, string? path)
    {
        ArgumentNullException.ThrowIfNull(root);
        string relative = path ?? string.Empty;
        relative = relative.StartsWith('/') ? relative[1..] : relative;
        relative = relative.EndsWith('/') ? relative[..^1] : relative;
        if (relative.Length == 0)
        {
            return root;
        }

        Folder current = root;
        foreach (string segment in relative.Split('/'))
        {
            Folder[] matches = [.. (current.Folders ?? []).Where(child => string.Equals(child?.Name?.Value, segment, StringComparison.Ordinal)).Take(2)];
            if (matches.Length != 1)
            {
                return null;
            }

            current = matches[0];
        }

        return current;
    }

    private static void CheckItems(List<ObjectRef>? items, string path, List<string> errors)
    {
        for (int i = 0; i < (items?.Count ?? 0); i++)
        {
            if (items![i] is null)
            {
                errors.Add(string.Create(CultureInfo.InvariantCulture, $"{path}/items[{i}]: The item is missing."));
            }
        }
    }

    // Sibling names are compared as given (ordinal), so two that differ only in case or spacing are distinct. The children
    // are pushed in reverse, so they are popped, and their errors listed, in document order.
    private static void CheckChildren(
        List<Folder>? children, string path, List<string> errors, Stack<(Folder Folder, string Path)> pending)
    {
        if (children is null)
        {
            return;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        for (int i = 0; i < children.Count; i++)
        {
            string at = string.Create(CultureInfo.InvariantCulture, $"{path}/folders[{i}]");
            if (children[i] is not { } child)
            {
                errors.Add($"{at}: The folder is missing.");
            }
            else if (child.Name?.Value is { } name && !names.Add(name))
            {
                errors.Add($"{at}/name/value: Another folder of the same parent folder has this name.");
            }
        }

        for (int i = children.Count - 1; i >= 0; i--)
        {
            if (children[i] is { } child)
            {
                pending.Push((child, string.Create(CultureInfo.InvariantCulture, $"{path}/folders[{i}]")));
            }
        }
    }
}
