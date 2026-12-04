// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Lists and reads the FHIR Connect files of a directory tree within the <see cref="FhirConnectLoadOptions"/> limits.
/// The root may itself be a link: it is resolved once. Below the root no link (symbolic link, junction or other
/// reparse point) is followed; each is listed so it is reported, and every file read must lie under the root.
/// </summary>
internal static class DirectoryReader
{
    private const string LinkReason = "it is a link (symbolic link, junction or other reparse point); links below the loaded directory are not followed";

    private static readonly EnumerationOptions OneLevel = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        MatchType = MatchType.Simple,
    };

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Lists every <c>*.yml</c>/<c>*.yaml</c> file under the resolved root, every link below it and every child directory
    /// that cannot be listed, by its <c>/</c>-separated relative path in ordinal order. Files are counted separately from
    /// links and unlistable directories, so neither takes a file's place; each count is bounded by
    /// <paramref name="maxFiles"/>. Past either bound listing stops, the entries are null and <c>Overflow</c> says which
    /// bound was passed. <paramref name="enumerate"/> replaces the one-level listing (tests inject listing failures).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The root (or the target of a linked root) does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The root itself cannot be listed.</exception>
    public static (DirectoryInfo Root, IReadOnlyList<DirectoryEntry>? Entries, string? Overflow) List(
        string path,
        int maxFiles,
        Func<DirectoryInfo, IEnumerable<FileSystemInfo>>? enumerate = null)
    {
        var listChildren = enumerate ?? (directory => directory.EnumerateFileSystemInfos("*", OneLevel));
        var root = ResolveRoot(path);
        var entries = new List<DirectoryEntry>();
        var (files, reported) = (0, 0);
        var reportedOverflow = $"more than {maxFiles} links or unreadable directories";
        var pending = new Stack<DirectoryInfo>([root]);
        while (pending.TryPop(out var directory))
        {
            var listed = 0;
            IEnumerator<FileSystemInfo>? children = null;
            try
            {
                children = listChildren(directory).GetEnumerator();
                while (children.MoveNext())
                {
                    listed++;
                    var entry = children.Current;

                    // Configuration hygiene, not a security boundary: a concurrent change to the folder can race this check.
                    // The mapping folder must be writable only by the operator.
                    var linked = IsLink(entry.Attributes);
                    if (!linked && entry is DirectoryInfo subdirectory)
                    {
                        pending.Push(subdirectory);
                        continue;
                    }

                    if (linked)
                    {
                        if (++reported > maxFiles)
                        {
                            return (root, null, reportedOverflow);
                        }
                    }
                    else if (!IsYaml(entry.Name))
                    {
                        continue;
                    }
                    else if (++files > maxFiles)
                    {
                        return (root, null, $"more than {maxFiles} FHIR Connect files");
                    }

                    entries.Add(new DirectoryEntry(Relative(root, entry), entry));
                }
            }
            catch (Exception ex) when (directory != root && ex is IOException or UnauthorizedAccessException)
            {
                // A child directory that cannot be listed, at the start or part-way, is reported rather than fatal to the
                // load. Entries listed before the failure are kept: each was listed correctly and is read on its own.
                if (++reported > maxFiles)
                {
                    return (root, null, reportedOverflow);
                }

                entries.Add(new DirectoryEntry(Relative(root, directory), directory, ListingFailure(listed, ex)));
            }
            finally
            {
                children?.Dispose();
            }
        }

        entries.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return (root, entries, null);
    }

    private static string ListingFailure(int listed, Exception failure)
    {
        var cause = $"{failure.GetType().Name}: {MessageText.Excerpt(failure.Message)}";
        return listed == 0
            ? $"the directory could not be listed, so nothing below it was loaded: {cause}"
            : $"the directory was only partly listed: the {listed} {(listed == 1 ? "entry" : "entries")} listed before the failure "
                + $"{(listed == 1 ? "was" : "were")} kept and the rest was not loaded: {cause}";
    }

    private static string Relative(DirectoryInfo root, FileSystemInfo entry) =>
        Path.GetRelativePath(root.FullName, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    /// Reads one listed entry. A link, or an entry outside <paramref name="root"/>, is rejected without being opened. The
    /// listed size is checked before the file is opened, and the read itself stops once it passes the limit (a file can
    /// grow after listing). A UTF-8 byte order mark is removed, as <see cref="File.ReadAllText(string)"/> does. A file that
    /// cannot be read (removed, locked or inaccessible since listing) is reported, so the other files still load.
    /// </summary>
    public static DocumentReadResult Read(DirectoryInfo root, DirectoryEntry entry, FhirConnectLoadOptions options)
    {
        var path = entry.Path;
        if (entry.ListingFailure is { } failure)
        {
            return new DocumentReadResult(null, [new FhirConnectIssue(
                FhirConnectIssueSeverity.Fatal,
                FhirConnectIssueCodes.FileUnreadable,
                failure,
                path,
                1,
                1,
                string.Empty)]);
        }

        if (entry.Info is not FileInfo file)
        {
            return Rejected(path, LinkReason);
        }

        if (!IsUnder(root.FullName, file.FullName))
        {
            return Rejected(path, "it is outside the loaded directory");
        }

        string? content;
        try
        {
            // Read fresh, just before opening: also catches an entry replaced by a link after it was listed.
            if (IsLink(File.GetAttributes(file.FullName)))
            {
                return Rejected(path, LinkReason);
            }

            if (file.Length > options.MaxFileBytes)
            {
                return new DocumentReadResult(null, [SafeYamlReader.FileTooLarge(path, file.Length, options)]);
            }

            content = ReadBounded(file.FullName, options.MaxFileBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DocumentReadResult(null, [Unreadable(path, ex)]);
        }

        return content is null
            ? new DocumentReadResult(null, [ReadPastLimit(path, options)])
            : FhirConnectDocumentReader.Read(new FhirConnectSource(path, content), options);
    }

    private static DirectoryInfo ResolveRoot(string path)
    {
        var root = new DirectoryInfo(Path.GetFullPath(path));
        if (root.LinkTarget is not null && root.ResolveLinkTarget(returnFinalTarget: true) is DirectoryInfo target)
        {
            root = new DirectoryInfo(Path.GetFullPath(target.FullName));
        }

        return root.Exists ? root : throw new DirectoryNotFoundException($"Could not find the FHIR Connect directory '{path}'.");
    }

    /// <summary>True when <paramref name="filePath"/> lies below the directory <paramref name="rootPath"/> (both made absolute first).</summary>
    internal static bool IsUnder(string rootPath, string filePath)
    {
        // A volume root (C:\ or /) already ends with a separator; add one only when it is absent.
        var root = Path.GetFullPath(rootPath);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return Path.GetFullPath(filePath).StartsWith(prefix, PathComparison);
    }

    private static bool IsLink(FileAttributes attributes) => (attributes & FileAttributes.ReparsePoint) != 0;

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

    private static DocumentReadResult Rejected(string path, string reason) =>
        new(null, [new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedPath, $"'{path}' is not read: {reason}", path, 1, 1, string.Empty)]);

    private static FhirConnectIssue Unreadable(string path, Exception failure) => new(
        FhirConnectIssueSeverity.Fatal,
        FhirConnectIssueCodes.FileUnreadable,
        $"the file could not be read: {failure.GetType().Name}: {MessageText.Excerpt(failure.Message)}",
        path,
        1,
        1,
        string.Empty);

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
