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
/// link (symbolic link or junction) is refused rather than followed, so nothing outside the folder is read. Failures are
/// fixed sentences naming the file relative to the tenant folder, never its content.
/// </summary>
internal static class BootstrapOptFiles
{
    /// <summary>The most OPT files one tenant's templates folder may hold.</summary>
    public const int MaxFiles = 1_000;

    /// <summary>The most bytes the OPT files of one tenant may have together (64 MiB).</summary>
    public const long MaxTotalBytes = 64L * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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

        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        List<BootstrapOptFile> files = [];
        List<string> failures = [];
        long remaining = MaxTotalBytes;
        foreach (FileInfo file in found)
        {
            string name = "templates/" + file.Name;
            if (file.LinkTarget is not null)
            {
                failures.Add($"The OPT file {name} is a link, which bootstrap does not follow.");
                continue;
            }

            byte[]? bytes = await ReadAtMostAsync(file, remaining, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
            {
                return ([], [string.Create(CultureInfo.InvariantCulture, $"The tenant's OPT files are larger than {MaxTotalBytes / (1024 * 1024)} MiB together.")]);
            }

            remaining -= bytes.Length;
            try
            {
                files.Add(new BootstrapOptFile(name, StrictUtf8.GetString(bytes)));
            }
            catch (DecoderFallbackException)
            {
                failures.Add($"The OPT file {name} is not UTF-8 text.");
            }
        }

        return (files, failures);
    }

    // Reads the file as it is read, not by its listed length, so a file that grows meanwhile is still bounded.
    private static async Task<byte[]?> ReadAtMostAsync(FileInfo file, long maxBytes, CancellationToken cancellationToken)
    {
        var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            var content = new ArrayBufferWriter<byte>();
            byte[] chunk = new byte[81_920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (content.WrittenCount + read > maxBytes)
                {
                    return null;
                }

                content.Write(chunk.AsSpan(0, read));
            }

            return content.WrittenSpan.ToArray();
        }
    }
}
