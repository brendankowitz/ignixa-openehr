// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

internal sealed class BuildDiagnostics(DiagnosticBudget budget)
{
    private readonly List<BuildIssue> _issues = [];

    public IReadOnlyList<BuildIssue> Issues => _issues;

    public bool Truncated { get; private set; }

    // Finalize is repeatable. Carry both the staging findings and their debit into each independent build.
    public BuildDiagnostics Snapshot()
    {
        var copy = new BuildDiagnostics(budget.Snapshot()) { Truncated = Truncated };
        copy._issues.AddRange(_issues);
        return copy;
    }

    public void Add(DiagnosticPath path, DiagnosticText message)
    {
        if (!Truncated)
        {
            Truncated = !budget.TryRender(path, string.Empty, message, out var location, out var description);
            _issues.Add(new BuildIssue(location, description));
        }
    }
}
