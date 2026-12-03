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
/// The output folder itself must not be a symbolic link or junction, and enumeration never descends
/// into one, so cleanup cannot delete files outside the output folder.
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
    /// <exception cref="InvalidOperationException">Two generated paths differ only by letter case; nothing is touched.</exception>
    /// <exception cref="IOException">The output folder is a symbolic link or junction; nothing is touched.</exception>
    public static GeneratedFileWriteResult Write(string outputDirectory, IReadOnlyDictionary<string, string> files)
    {
        EnsureNoCaseOnlyDifferences(files.Keys);
        if (Directory.Exists(outputDirectory) && new DirectoryInfo(outputDirectory).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException($"Output folder {outputDirectory} is a symbolic link or junction; refusing to clean it.");
        }

        Directory.CreateDirectory(outputDirectory);

        var staleDeleted = 0;
        foreach (var path in Directory.EnumerateFiles(outputDirectory, "*.cs", SkipLinks).ToList())
        {
            File.Delete(path);
            if (!files.ContainsKey(Path.GetRelativePath(outputDirectory, path).Replace('\\', '/')))
            {
                staleDeleted++;
            }
        }

        var emptyDirectories = Directory
            .EnumerateDirectories(outputDirectory, "*", SkipLinks)
            .OrderByDescending(d => d.Length)
            .ToList();
        foreach (var directory in emptyDirectories.Where(d => !Directory.EnumerateFileSystemEntries(d, "*", AnyEntry).Any()))
        {
            Directory.Delete(directory);
        }

        foreach (var (relativePath, content) in files)
        {
            var path = Path.Combine(outputDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Utf8NoBom.GetBytes(content));
        }

        return new GeneratedFileWriteResult(files.Count, staleDeleted);
    }

    /// <summary>
    /// Generated file paths, and the folders they imply, must not differ only by letter case: a
    /// case-insensitive file system would merge them.
    /// </summary>
    private static void EnsureNoCaseOnlyDifferences(IEnumerable<string> files)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            Check(file);
            for (var separator = file.LastIndexOf('/'); separator > 0; separator = file.LastIndexOf('/', separator - 1))
            {
                Check(file[..separator]);
            }
        }

        void Check(string path)
        {
            if (!seen.TryAdd(path, path) && seen[path] != path)
            {
                throw new InvalidOperationException($"Generated paths {seen[path]} and {path} differ only by letter case.");
            }
        }
    }
}
