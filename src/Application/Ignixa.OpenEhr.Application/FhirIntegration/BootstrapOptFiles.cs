// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Reads the OPT files of a tenant's bootstrap <c>templates</c> folder within fixed bounds: its <c>*.opt</c> files
/// (extension matched case-insensitively on every platform) directly in the folder, never below it, at most
/// <see cref="MaxFiles"/> of them and <see cref="MaxTotalBytes"/> bytes together, each strict UTF-8 text. A file that is a
/// link (symbolic link or junction) is refused rather than followed, so nothing outside the folder is read. One leading
/// UTF-8 byte order mark is not part of a file's text, as on HTTP upload. Failures are
/// fixed sentences naming the file relative to the tenant folder, never its content, its absolute path or an
/// exception's message; a folder that cannot be listed or a file that cannot be opened or read (an
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>) is such a failure.
/// </summary>
/// <remarks>
/// .NET cannot open a file without following a link, so a file is checked for being a link both before it is opened
/// and after (through its path, while the handle is open): a file replaced by a link between the listing and the open
/// is refused. A file replaced by a link and back within that window is not detected; the bootstrap tree is
/// operator-owned configuration (see <see cref="FhirIntegrationOptions.BootstrapPath"/>), so who can write it is the
/// operator's to control.
/// </remarks>
internal static class BootstrapOptFiles
{
    /// <summary>The most OPT files one tenant's templates folder may hold.</summary>
    public const int MaxFiles = 1_000;

    /// <summary>The most bytes the OPT files of one tenant may have together (64 MiB).</summary>
    public const long MaxTotalBytes = 64L * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static ReadOnlySpan<byte> Utf8Mark => [0xEF, 0xBB, 0xBF];

    private static readonly EnumerationOptions TopLevelOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.None,
        IgnoreInaccessible = false,
        MatchType = MatchType.Simple,
    };

    /// <summary>Reads the OPT files of <paramref name="folder"/>, ordered by file name (ordinal).</summary>
    /// <returns>The files, or the fixed failures; a bound exceeded is the only failure then.</returns>
    public static async Task<(IReadOnlyList<BootstrapOptFile> Files, IReadOnlyList<string> Failures)> ReadAsync(
        DirectoryInfo folder, CancellationToken cancellationToken)
    {
        List<FileInfo> found = [];
        try
        {
            foreach (FileInfo file in folder.EnumerateFiles("*", TopLevelOnly))
            {
                if (!string.Equals(file.Extension, ".opt", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (found.Count == MaxFiles)
                {
                    return ([], [string.Create(CultureInfo.InvariantCulture, $"The tenant's templates folder holds more than {MaxFiles} OPT files.")]);
                }

                found.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ([], ["The tenant's templates folder cannot be read."]);
        }

        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        List<BootstrapOptFile> files = [];
        List<string> failures = [];
        long remaining = MaxTotalBytes;
        foreach (FileInfo file in found)
        {
            string name = "templates/" + file.Name;
            (byte[]? Bytes, bool Link) read;
            try
            {
                read = IsLink(file) ? (null, true) : await ReadAtMostAsync(file, remaining, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add($"The OPT file {name} cannot be read.");
                continue;
            }

            if (read.Link)
            {
                failures.Add($"The OPT file {name} is a link, which bootstrap does not follow.");
                continue;
            }

            if (read.Bytes is not { } bytes)
            {
                return ([], [string.Create(CultureInfo.InvariantCulture, $"The tenant's OPT files are larger than {MaxTotalBytes / (1024 * 1024)} MiB together.")]);
            }

            remaining -= bytes.Length;
            try
            {
                files.Add(new BootstrapOptFile(name, StrictUtf8.GetString(WithoutOneUtf8Mark(bytes))));
            }
            catch (DecoderFallbackException)
            {
                failures.Add($"The OPT file {name} is not UTF-8 text.");
            }
        }

        return (files, failures);
    }

    // Exactly one leading UTF-8 byte order mark is not part of the text, as on upload (the Api's TemplateXmlEncoding),
    // so a file and the same bytes uploaded over HTTP compare equal; a second mark is the character U+FEFF, kept.
    private static ReadOnlySpan<byte> WithoutOneUtf8Mark(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Utf8Mark) ? bytes.AsSpan(Utf8Mark.Length) : bytes;

    /// <summary>
    /// Whether <paramref name="entry"/> is a link (symbolic link or junction) now. The metadata is looked up afresh:
    /// <see cref="FileSystemInfo.LinkTarget"/> is cached on the instance after its first read (null included), so without
    /// <see cref="FileSystemInfo.Refresh"/> the check after the open would repeat the answer of the check before it.
    /// </summary>
    internal static bool IsLink(FileSystemInfo entry)
    {
        entry.Refresh();
        return entry.LinkTarget is not null;
    }

    // Reads the file as it is read, not by its listed length, so a file that grows meanwhile is still bounded: no bytes
    // when it has more than maxBytes. Link is true, with no bytes, when its path is a link once it is open (see the remarks).
    private static async Task<(byte[]? Bytes, bool Link)> ReadAtMostAsync(FileInfo file, long maxBytes, CancellationToken cancellationToken)
    {
        var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            if (IsLink(file))
            {
                return (null, true);
            }

            var content = new ArrayBufferWriter<byte>();
            byte[] chunk = new byte[81_920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (content.WrittenCount + read > maxBytes)
                {
                    return (null, false);
                }

                content.Write(chunk.AsSpan(0, read));
            }

            return (content.WrittenSpan.ToArray(), false);
        }
    }
}
