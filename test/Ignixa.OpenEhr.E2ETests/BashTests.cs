// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.E2ETests;

/// <summary>
/// The runner the deploy script tests use (<see cref="Bash"/>): what a script sees of the test machine. They need no
/// stack, so they are not E2E tests and run in CI; they skip only where there is no usable bash.
/// </summary>
public sealed class BashTests
{
    private const string Sentinel = "IGNIXA_OPENEHR_E2E_BASH_SENTINEL";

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
}
