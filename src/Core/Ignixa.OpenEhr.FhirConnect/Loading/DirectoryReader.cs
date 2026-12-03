// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Lists and reads the FHIR Connect files of a directory tree within the <see cref="FhirConnectLoadOptions"/> limits.</summary>
internal static class DirectoryReader
{
    private static readonly EnumerationOptions Recursive = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        MatchType = MatchType.Simple,
    };

    /// <summary>
    /// Lists every <c>*.yml</c>/<c>*.yaml</c> file under <paramref name="root"/> by its <c>/</c>-separated relative path,
    /// in ordinal order. Stops enumerating, and returns null, as soon as there are more than <paramref name="maxFiles"/>.
    /// </summary>
    public static IReadOnlyList<(string Path, FileInfo File)>? List(string root, int maxFiles)
    {
        var files = new List<(string Path, FileInfo File)>();
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Recursive))
        {
            if (!IsYaml(file.Name))
            {
                continue;
            }

            if (files.Count == maxFiles)
            {
                return null;
            }

            files.Add((Path.GetRelativePath(root, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), file));
        }

        files.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return files;
    }

    /// <summary>
    /// Reads one listed file. Its size on disk is checked before it is opened, so an oversize file is never read;
    /// the reader checks the UTF-8 size of the text again.
    /// </summary>
    public static DocumentReadResult Read(string path, FileInfo file, FhirConnectLoadOptions options) =>
        file.Length > options.MaxFileBytes
            ? new DocumentReadResult(null, [SafeYamlReader.FileTooLarge(path, file.Length, options)])
            : FhirConnectDocumentReader.Read(new FhirConnectSource(path, File.ReadAllText(file.FullName)), options);

    private static bool IsYaml(string name) =>
        name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);
}
