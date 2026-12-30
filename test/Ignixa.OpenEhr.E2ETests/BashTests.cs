// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics;

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The runner the deploy script tests use (<see cref="Bash"/>): what a script sees of the test machine. They need no
/// stack, so they are not E2E tests and run in CI; they skip only where there is no bash 4 or later.
/// </summary>
public sealed class BashTests
{
    private const string Sentinel = "IGNIXA_OPENEHR_E2E_BASH_SENTINEL";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2);

    // Time to start bash and kill its process tree, beyond the deadline.
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);

    // The test's own bound, independent of Bash.Run's.
    private static readonly TimeSpan OuterBound = TimeSpan.FromSeconds(15);

    [BashFact]
    public void GivenAVariableOfTheTestProcess_WhenAScriptRuns_ThenTheScriptDoesNotSeeIt()
    {
        Environment.SetEnvironmentVariable(Sentinel, "inherited");
        try
        {
            Bash.Run($"printf '%s' \"${{{Sentinel}-unset}}\"", new Dictionary<string, string>()).ShouldBe((0, "unset"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Sentinel, null);
        }
    }

    [BashFact]
    public void GivenTestValues_WhenAScriptRuns_ThenItSeesThemAndFindsToolsOnPath()
    {
        Bash.Run("printf '%s' \"$GIVEN\" | tr a-z A-Z", new Dictionary<string, string> { ["GIVEN"] = "value" })
            .ShouldBe((0, "VALUE"));
    }

    // Selection over stub probes: no test machine has every bash version, and macOS's /bin/bash is 3.2.
    [Fact]
    public void GivenOnlyABashOlderThanFour_WhenSelected_ThenNoneIsChosenAndTheReasonNamesTheVersionFound()
    {
        (string? executable, string? reason) = Bash.Select(["/bin/bash"], _ => (3, "3.2.57(1)-release"));

        executable.ShouldBeNull();
        reason.ShouldNotBeNull().ShouldContain("3.2.57(1)-release");
        reason.ShouldContain("/bin/bash");
        reason.ShouldContain("bash 4");
    }

    [Fact]
    public void GivenAnOldBashFirstAndANewerOneLater_WhenSelected_ThenTheNewerOneIsChosen()
    {
        var versions = new Dictionary<string, (int, string)?>
        {
            ["/bin/bash"] = (3, "3.2.57(1)-release"),
            ["/opt/homebrew/bin/bash"] = (5, "5.2.37(1)-release"),
        };

        Bash.Select(versions.Keys, candidate => versions[candidate]).ShouldBe(("/opt/homebrew/bin/bash", (string?)null));
    }

    [Fact]
    public void GivenABashThatCannotReportItsVersion_WhenSelected_ThenItIsPassedOverWithTheReason()
    {
        (string? executable, string? reason) = Bash.Select(["/usr/bin/bash"], _ => null);

        executable.ShouldBeNull();
        reason.ShouldNotBeNull().ShouldContain("/usr/bin/bash");
        reason.ShouldContain("did not report its version");
    }

    [Fact]
    public void GivenNoBash_WhenSelected_ThenTheReasonSaysNoneWasFound()
    {
        (string? executable, string? reason) = Bash.Select([], _ => throw new InvalidOperationException("nothing to probe"));

        executable.ShouldBeNull();
        reason.ShouldNotBeNull().ShouldStartWith("bash was not found");
    }

    [BashFact]
    public void GivenTheSelectedBash_WhenAskedItsVersion_ThenItIsAtLeastFour()
    {
        (int exitCode, string major) = Bash.Run("printf '%s' \"${BASH_VERSINFO[0]}\"", new Dictionary<string, string>());

        exitCode.ShouldBe(0);
        int.Parse(major, System.Globalization.CultureInfo.InvariantCulture).ShouldBeGreaterThanOrEqualTo(4);
    }

    // Each script leaves a child holding bash's standard output and error open, so reading them to the end would wait for
    // it: after bash exits, while bash waits for it, and with the rest of a script larger than the pipe's buffer unread,
    // so that writing it blocks too. The child sleeps longer than OuterBound, so a Run that waits fails here instead of
    // hanging the test run. Run's kill cannot be relied on to reach the child (it is out of bash's process tree once bash
    // has exited, and with Git for Windows' bash always, as MSYS's fork emulation breaks the Windows parent chain), and on
    // Windows the child also holds handles the test host inherited, so the test kills it, by the pid it recorded.
    [BashTheory]
    [InlineData("exit 0\n", 0)]
    [InlineData("wait\n", 0)]
    [InlineData("wait\n", 1 << 20)]
    public async Task GivenAScriptWhoseChildKeepsItsOutputOpen_WhenRun_ThenItFailsWithinTheDeadline(string then, int unreadInput)
    {
        string pidFile = Path.Combine(Path.GetTempPath(), $"ignixa-bash-{Guid.NewGuid():N}.pid").Replace('\\', '/');
        var environment = new Dictionary<string, string> { ["PID_FILE"] = pidFile };
        string script = "sleep 30 &\necho $! > \"$PID_FILE\"\n" + then + "#" + new string('x', unreadInput) + "\n";
        try
        {
            var clock = Stopwatch.StartNew();
            Task<(int ExitCode, string Output)> run = Task.Run(() => Bash.Run(script, environment, Deadline));

            using var outer = new CancellationTokenSource();
            Task first = await Task.WhenAny(run, Task.Delay(OuterBound, outer.Token));
            await outer.CancelAsync();

            first.ShouldBeSameAs(run, "Bash.Run did not return: it is still waiting for the script or its output");
            (await Should.ThrowAsync<TimeoutException>(run)).Message.ShouldBe(Bash.TimedOut);
            clock.Elapsed.ShouldBeLessThan(Deadline + Slack);
        }
        finally
        {
            if (File.Exists(pidFile))
            {
                Bash.Run("kill \"$(cat \"$PID_FILE\")\" 2>/dev/null || true\n", environment);
                File.Delete(pidFile);
            }
        }
    }
}
