// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>One hand-written alternative to the numeric population statement, with the schema or data change it needs.</summary>
internal sealed record AqlBenchmarkCandidate(string Name, string Template, string? Setup)
{
    private const string CurrentPrefix = "CURRENT";
    private const string CurrentOption = "OPTION (RECOMPILE)";

    /// <summary>The setup script's batches; a line holding only <c>GO</c>, in any case, ends one. Empty batches are dropped.</summary>
    public IReadOnlyList<string> SetupBatches
    {
        get
        {
            List<string> batches = [];
            List<string> batch = [];
            foreach (string line in (Setup ?? string.Empty).ReplaceLineEndings("\n").Split('\n').Append("GO"))
            {
                if (!line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
                {
                    batch.Add(line);
                    continue;
                }

                string text = string.Join('\n', batch);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    batches.Add(text);
                }

                batch.Clear();
            }

            return batches;
        }
    }

    /// <summary>
    /// Refuses candidates that cannot be timed one after another in one database: a setup stays in place, so an index or
    /// indexed view of one candidate could speed up another.
    /// </summary>
    public static void RequireComparableTimings(IReadOnlyList<AqlBenchmarkCandidate> candidates)
    {
        if (candidates.Count > 1 && candidates.FirstOrDefault(c => c.Setup is not null) is { } changed)
        {
            throw new InvalidOperationException($"The candidate '{changed.Name}' has a setup, which would stay in place for the others. Time it alone, on a restored database.");
        }
    }

    public string For(CompiledAqlQuery current, string comparison)
    {
        if (Template.StartsWith(CurrentPrefix, StringComparison.Ordinal))
        {
            string[] parts = current.Sql.Split(CurrentOption);
            parts.Length.ShouldBe(2);
            return parts[0] + CurrentOption[..^1] + Template[CurrentPrefix.Length..].Trim() + ")" + parts[1];
        }

        string operand = AqlSqlCompiler.DecimalOperand(current.Parameters.Select(p => (p.ParameterName, p.SqlDbType))).ShouldNotBeNull();
        string symbol = comparison.Split(' ')[0] is "!=" ? "<>" : comparison.Split(' ')[0];
        return Template.Replace("{comparison}", symbol + " " + operand, StringComparison.Ordinal)
            .Replace("{json}", current.JsonControl!.Sql, StringComparison.Ordinal);
    }
}
