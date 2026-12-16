// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// Runs a bash script from a deploy file on the test machine: bash 4 or later (the scripts need it) on Linux and macOS,
/// Git for Windows' bash on Windows. The Windows <c>bash.exe</c> launcher of WSL is never run, not even to ask its
/// version: it runs the script in a Linux distribution that does not see the environment given here.
/// </summary>
internal static class Bash
{
    /// <summary>The fixed message of the <see cref="TimeoutException"/> thrown by a run that overruns its deadline.</summary>
    public const string TimedOut =
        "The script did not finish, or something it started kept its output open, within the deadline; bash's process tree was killed.";

    private const string NotFound =
        "bash was not found (on PATH, or Git for Windows' bin\\bash.exe), so the deploy scripts cannot be run here; the structural guards still run.";

    private const int MinimumMajorVersion = 4;

    private static readonly TimeSpan DefaultDeadline = TimeSpan.FromSeconds(30);

    // Probing runs while tests are discovered, once per candidate until one qualifies.
    private static readonly TimeSpan ProbeDeadline = TimeSpan.FromSeconds(10);

    // Git for Windows' bash (an MSYS2 program) needs the Windows system directories and a temporary directory.
    private static readonly string[] InheritedVariables = OperatingSystem.IsWindows()
        ? ["PATH", "SYSTEMROOT", "WINDIR", "TEMP", "TMP"]
        : ["PATH"];

    private static readonly Lazy<(string? Executable, string? SkipReason)> Located = new(() => Select(Candidates(), ProbeVersion));

    /// <summary>The bash executable (version 4 or later), or null when there is none.</summary>
    public static string? Executable => Located.Value.Executable;

    /// <summary>Why a test that needs bash cannot run here, or null when it can.</summary>
    public static string? SkipReason => Located.Value.SkipReason;

    /// <summary>
    /// Runs <paramref name="script"/> (fed on standard input, so it needs no quoting) with only <c>PATH</c> (and on
    /// Windows the system and temporary directories) of the test process's environment plus
    /// <paramref name="environment"/>, and returns its exit code and its standard output and error together.
    /// </summary>
    public static (int ExitCode, string Output) Run(string script, IReadOnlyDictionary<string, string> environment)
        => Run(script, environment, DefaultDeadline);

    /// <summary>
    /// As <see cref="Run(string, IReadOnlyDictionary{string, string})"/>, within <paramref name="deadline"/>: when the
    /// script has not finished, or its output has not ended, by then, bash's process tree is killed and
    /// <see cref="TimeoutException"/> is thrown with <see cref="TimedOut"/>. That kill reaches only what the Windows or
    /// Linux process tree still links to bash: a process the script started that has outlived bash, and with Git for
    /// Windows' bash any process the script forked (MSYS's fork emulation breaks the Windows parent chain), is not
    /// killed; it is abandoned, still holding the output.
    /// </summary>
    internal static (int ExitCode, string Output) Run(string script, IReadOnlyDictionary<string, string> environment, TimeSpan deadline)
        => Run(Executable ?? throw new InvalidOperationException(SkipReason), script, environment, deadline);

    /// <summary>
    /// The first of <paramref name="candidates"/> whose version, as <paramref name="probe"/> reports it, is 4 or later,
    /// or why there is none. The deploy scripts need bash 4 (for example <c>${name,,}</c>); macOS ships bash 3.2.
    /// </summary>
    internal static (string? Executable, string? SkipReason) Select(IEnumerable<string> candidates, Func<string, (int Major, string Version)?> probe)
    {
        var passedOver = new List<string>();
        foreach (string candidate in candidates)
        {
            (int Major, string Version)? found = probe(candidate);
            if (found is { Major: >= MinimumMajorVersion })
            {
                return (candidate, null);
            }

            passedOver.Add(found is { } old ? $"{candidate} is bash {old.Version}" : $"{candidate} did not report its version");
        }

        return passedOver.Count == 0
            ? (null, NotFound)
            : (null, $"No bash {MinimumMajorVersion} or later was found ({string.Join("; ", passedOver)}), and the deploy scripts need it (for example for ${{name,,}}), so they cannot be run here; put a newer bash on PATH (on macOS, for example Homebrew's). The structural guards still run.");
    }

    // The candidate's ${BASH_VERSINFO[0]} and $BASH_VERSION, or null when it does not start, fails or overruns.
    private static (int Major, string Version)? ProbeVersion(string candidate)
    {
        (int ExitCode, string Output) result;
        try
        {
            result = Run(candidate, "printf '%s %s' \"${BASH_VERSINFO[0]}\" \"$BASH_VERSION\"\n", new Dictionary<string, string>(), ProbeDeadline);
        }
        catch (Exception exception) when (exception is Win32Exception or TimeoutException or AggregateException)
        {
            return null;
        }

        string[] parts = result.Output.Split(' ', 2);
        return result.ExitCode == 0 && parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            ? (major, parts[1])
            : null;
    }

    private static (int ExitCode, string Output) Run(string executable, string script, IReadOnlyDictionary<string, string> environment, TimeSpan deadline)
    {
        var start = new ProcessStartInfo(executable)
        {
            ArgumentList = { "--noprofile", "--norc", "-s" },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            UseShellExecute = false,
        };

        // Nothing of the test machine reaches the script but what bash needs to start and find its tools: a host
        // secret in the test process stays out, and so does $BASH_ENV (sourced first by a non-interactive bash).
        start.Environment.Clear();
        foreach (string name in InheritedVariables)
        {
            if (Environment.GetEnvironmentVariable(name) is { } inherited)
            {
                start.Environment[name] = inherited;
            }
        }

        foreach ((string name, string value) in environment)
        {
            start.Environment[name] = value;
        }

        Process process = Process.Start(start) ?? throw new InvalidOperationException("bash did not start.");

        // One deadline for all of it: the script's input, bash's exit, and the end of its output, which a process the
        // script left behind can hold open after bash has exited.
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task all = Task.WhenAll(WriteAsync(process.StandardInput, script), process.WaitForExitAsync(), output, error);

        // Blocks: the tests and the attribute constructors that call this are synchronous. A fault (such as a refused
        // write) surfaces as an AggregateException around it.
        if (!all.Wait(deadline))
        {
            // Not disposed: its reads may never end (a process left behind holds the pipes), so it is abandoned with them.
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(TimedOut);
        }

        using (process)
        {
            return (process.ExitCode, output.Result + error.Result);
        }
    }

    private static async Task WriteAsync(StreamWriter input, string script)
    {
        await input.WriteAsync(script.Replace("\r\n", "\n", StringComparison.Ordinal));
        await input.DisposeAsync();
    }

    // Existing bash executables, in search order: PATH, then on Windows Git for Windows' default install. WSL's
    // launchers are left out before anything is run.
    private static IEnumerable<string> Candidates()
    {
        string name = OperatingSystem.IsWindows() ? "bash.exe" : "bash";
        IEnumerable<string> candidates = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(directory => Path.Combine(directory, name));
        if (OperatingSystem.IsWindows())
        {
            candidates = candidates
                .Where(candidate => !IsWslLauncher(candidate))
                .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", name));
        }

        return candidates.Where(File.Exists).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    // WSL's launchers: %SystemRoot%\System32\bash.exe and the Store's %LOCALAPPDATA%\Microsoft\WindowsApps\bash.exe.
    private static bool IsWslLauncher(string candidate)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(candidate)) ?? string.Empty;
        return string.Equals(directory, Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)
            || directory.EndsWith(Path.Combine("Microsoft", "WindowsApps"), StringComparison.OrdinalIgnoreCase);
    }
}
