// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Creates file-system links for tests. A directory link is a symbolic link, or, where the OS denies symbolic links
/// (Windows without Developer Mode), a junction. A file link can only be a symbolic link.
/// </summary>
internal static class FileSystemLinks
{
    private static readonly Lazy<string?> DirectoryLinkProblem = new(() => Probe(isDirectory: true));
    private static readonly Lazy<string?> FileLinkProblem = new(() => Probe(isDirectory: false));

    /// <summary>Gets why directory links cannot be created here, or null when they can.</summary>
    public static string? DirectoryLinksUnavailable => DirectoryLinkProblem.Value;

    /// <summary>Gets why file links cannot be created here, or null when they can.</summary>
    public static string? FileLinksUnavailable => FileLinkProblem.Value;

    public static void CreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            CreateJunction(link, target);
        }
    }

    public static void CreateFileLink(string link, string target) => File.CreateSymbolicLink(link, target);

    private static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.WaitForExit();
        if (process.ExitCode != 0 || !Directory.Exists(link))
        {
            throw new IOException($"mklink /J failed with exit code {process.ExitCode}: {process.StandardError.ReadToEnd()}");
        }
    }

    private static string? Probe(bool isDirectory)
    {
        var root = Path.Combine(Path.GetTempPath(), "fhirconnect-link-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var target = Path.Combine(root, "target");
            var link = Path.Combine(root, "link");
            if (isDirectory)
            {
                Directory.CreateDirectory(target);
                CreateDirectoryLink(link, target);
            }
            else
            {
                File.WriteAllText(target, string.Empty);
                CreateFileLink(link, target);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{(isDirectory ? "Directory" : "File")} links cannot be created on this machine: {ex.Message}";
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
