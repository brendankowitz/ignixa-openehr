// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>
/// Writes generator output into a folder: rewrites only files whose bytes change, deletes
/// <c>*.cs</c> files the generator no longer produces, then removes empty subfolders.
/// </summary>
internal static class GeneratedFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static GeneratedFileWriteResult Write(string outputDirectory, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(outputDirectory);
        int written = 0, unchanged = 0, deleted = 0;
        foreach (var (relativePath, content) in files)
        {
            var path = Path.Combine(outputDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var bytes = Utf8NoBom.GetBytes(content);
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                unchanged++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            written++;
        }

        foreach (var path in Directory.EnumerateFiles(outputDirectory, "*.cs", SearchOption.AllDirectories).ToList())
        {
            if (!files.ContainsKey(Path.GetRelativePath(outputDirectory, path).Replace('\\', '/')))
            {
                File.Delete(path);
                deleted++;
            }
        }

        var emptyDirectories = Directory
            .EnumerateDirectories(outputDirectory, "*", SearchOption.AllDirectories)
            .OrderByDescending(d => d.Length)
            .Where(d => !Directory.EnumerateFileSystemEntries(d).Any())
            .ToList();
        foreach (var directory in emptyDirectories)
        {
            Directory.Delete(directory);
        }

        return new GeneratedFileWriteResult(written, unchanged, deleted);
    }
}
