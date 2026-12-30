// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>
/// Writes generator output by clean-then-write: delete every existing <c>*.cs</c> file under the
/// output folder, remove folders left empty, then write every generated file fresh. One run
/// therefore leaves exactly the generated path set, with exact letter case, on any file system.
/// Other files (such as <c>.gitattributes</c>) are kept.
/// </summary>
/// <remarks>
/// A preflight runs before anything is deleted or written and refuses (throws) when:
/// two generated paths differ only by letter case; the output folder, or any existing folder or file
/// on the way to a destination, is a symbolic link or junction (or a destination would resolve
/// outside the output folder); a file stands where a generated folder is required, or a non-empty
/// folder where a generated file is required, and cleanup would not remove it; or an existing folder
/// differs from a generated folder only by letter case and holds something cleanup does not delete,
/// so on a case-insensitive file system it would survive with the wrong spelling. Enumeration never
/// descends into links.
/// </remarks>
public static class GeneratedFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // MatchCasing: on a case-sensitive file system "*.cs" would miss a stale "Old.CS".
    private static readonly EnumerationOptions SkipLinks = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
        MatchCasing = MatchCasing.CaseInsensitive,
    };

    private static readonly EnumerationOptions AnyEntry = new() { AttributesToSkip = 0 };

    /// <param name="outputDirectory">The folder to write into; created when missing.</param>
    /// <param name="files">Contents keyed by path relative to <paramref name="outputDirectory"/>, with forward slashes.</param>
    /// <exception cref="InvalidOperationException">
    /// Two generated paths differ only by letter case, or a path is not a plain relative path; nothing is touched.
    /// </exception>
    /// <exception cref="IOException">The preflight found a link or a wrong-case folder; nothing is touched.</exception>
    public static GeneratedFileWriteResult Write(string outputDirectory, IReadOnlyDictionary<string, string> files)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory));
        var expectedFolders = ExpectedFolders(files.Keys);
        Preflight(root, files.Keys, expectedFolders);

        Directory.CreateDirectory(root);
        var staleDeleted = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SkipLinks).ToList())
        {
            File.Delete(path);
            if (!files.ContainsKey(RelativePath(root, path)))
            {
                staleDeleted++;
            }
        }

        var directories = Directory.EnumerateDirectories(root, "*", SkipLinks).OrderByDescending(d => d.Length).ToList();
        foreach (var directory in directories.Where(d => !Directory.EnumerateFileSystemEntries(d, "*", AnyEntry).Any()))
        {
            Directory.Delete(directory);
        }

        foreach (var (relativePath, content) in files)
        {
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Utf8NoBom.GetBytes(content));
        }

        return new GeneratedFileWriteResult(files.Count, staleDeleted);
    }

    /// <summary>
    /// The folders the generated files imply, keyed case-insensitively to their exact spelling.
    /// Throws when generated files or folders differ only by letter case: a case-insensitive file
    /// system would merge them.
    /// </summary>
    private static Dictionary<string, string> ExpectedFolders(IEnumerable<string> files)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            Check(file);
            for (var separator = file.LastIndexOf('/', StringComparison.Ordinal); separator > 0; separator = file.LastIndexOf('/', separator - 1, StringComparison.Ordinal))
            {
                var folder = file[..separator];
                Check(folder);
                folders[folder] = folder;
            }
        }

        return folders;

        void Check(string path)
        {
            if (!seen.TryAdd(path, path) && seen[path] != path)
            {
                throw new InvalidOperationException($"Generated paths {seen[path]} and {path} differ only by letter case.");
            }
        }
    }

    private static void Preflight(string root, IEnumerable<string> files, Dictionary<string, string> expectedFolders)
    {
        if (IsLink(root))
        {
            throw new IOException($"Output folder {root} is a symbolic link or junction; refusing to clean or write through it.");
        }

        foreach (var file in files)
        {
            EnsurePlainDestination(root, file);
        }

        if (Directory.Exists(root))
        {
            EnsureNoSurvivingCaseVariantFolders(root, expectedFolders);
        }
    }

    /// <summary>
    /// The destination resolves inside <paramref name="root"/>, and no existing folder or file between
    /// the root and the destination is a link.
    /// </summary>
    private static void EnsurePlainDestination(string root, string relativePath)
    {
        var segments = relativePath.Split('/');
        if (segments.Any(s => s.Length == 0 || s is "." or ".." || s.Contains('\\', StringComparison.Ordinal) || Path.IsPathRooted(s))
            || !Path.GetFullPath(Path.Combine(root, relativePath)).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Generated path {relativePath} is not a plain path inside {root}.");
        }

        var current = root;
        for (var i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            if (IsLink(current))
            {
                throw new IOException(
                    $"{current} is a symbolic link or junction; generated file {relativePath} would be written through it. Remove the link and rerun.");
            }

            var isDestination = i == segments.Length - 1;
            if (Directory.Exists(current))
            {
                // Cleanup removes a folder only once it is empty of everything but *.cs files.
                if (isDestination && SurvivesCleanup(current))
                {
                    throw new IOException($"{current} is a folder where generated file {relativePath} must be written. Remove or rename it and rerun.");
                }

                continue;
            }

            // Cleanup deletes *.cs files only, so any other file where a folder is required stays in the way.
            if (!isDestination && File.Exists(current) && !current.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"{current} is a file where generated folder for {relativePath} must be created. Remove or rename it and rerun.");
            }

            return;
        }
    }

    private static void EnsureNoSurvivingCaseVariantFolders(string root, Dictionary<string, string> expectedFolders)
    {
        foreach (var directory in Directory.EnumerateDirectories(root, "*", SkipLinks))
        {
            var relative = RelativePath(root, directory);
            if (expectedFolders.TryGetValue(relative, out var expected) && expected != relative && SurvivesCleanup(directory))
            {
                throw new IOException(
                    $"Folder {directory} differs from generated folder {expected} only by letter case and holds files the generator does not own, "
                    + $"so cleanup cannot remove it. Rename it to {expected} (or move its other files away) and rerun.");
            }
        }
    }

    /// <summary>Whether cleanup leaves the folder in place: it holds a link or a non-<c>*.cs</c> file, at any depth.</summary>
    private static bool SurvivesCleanup(string directory) =>
        Directory.EnumerateFileSystemEntries(directory, "*", AnyEntry).Any(entry =>
            IsLink(entry)
            || (Directory.Exists(entry)
                ? SurvivesCleanup(entry)
                : !entry.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)));

    /// <summary>A symbolic link, junction or other reparse point; true for dangling links too.</summary>
    private static bool IsLink(string path) =>
        new FileInfo(path).LinkTarget is not null
        || ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint));

    private static string RelativePath(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
