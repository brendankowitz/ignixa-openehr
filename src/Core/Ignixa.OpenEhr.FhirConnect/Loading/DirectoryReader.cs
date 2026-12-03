// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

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
    /// Reads one listed file. Its size on disk is checked before it is opened, so an oversize file is not read. The
    /// listed size can be wrong (a symlink lists its own size; a file can grow after listing), so the read itself also
    /// stops once it passes the limit. A UTF-8 byte order mark is removed, as <see cref="File.ReadAllText(string)"/> does.
    /// </summary>
    public static DocumentReadResult Read(string path, FileInfo file, FhirConnectLoadOptions options)
    {
        if (file.Length > options.MaxFileBytes)
        {
            return new DocumentReadResult(null, [SafeYamlReader.FileTooLarge(path, file.Length, options)]);
        }

        return ReadBounded(file.FullName, options.MaxFileBytes) is { } content
            ? FhirConnectDocumentReader.Read(new FhirConnectSource(path, content), options)
            : new DocumentReadResult(null, [ReadPastLimit(path, options)]);
    }

    /// <summary>Returns the file's text, or null as soon as more than <paramref name="maxBytes"/> bytes arrive.</summary>
    private static string? ReadBounded(string fullName, int maxBytes)
    {
        using var stream = new FileStream(fullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var bytes = new MemoryStream();
        var chunk = new byte[Math.Min(maxBytes + 1L, 81_920)];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (bytes.Length + read > maxBytes)
            {
                return null;
            }

            bytes.Write(chunk, 0, read);
        }

        bytes.Position = 0;
        using var reader = new StreamReader(bytes, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static FhirConnectIssue ReadPastLimit(string path, FhirConnectLoadOptions options) => new(
        FhirConnectIssueSeverity.Fatal,
        FhirConnectIssueCodes.YamlLimit,
        $"reading stopped: the file holds more than {options.MaxFileBytes} bytes, the limit",
        path,
        1,
        1,
        string.Empty);

    private static bool IsYaml(string name) =>
        name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);
}
