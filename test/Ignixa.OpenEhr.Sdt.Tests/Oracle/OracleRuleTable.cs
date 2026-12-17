// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The committed difference table <c>Oracle/oracle-differences.json</c>: the rules that classify every difference
/// between this generator and the EHRbase captures. Every difference must be classified by exactly one rule.
/// </summary>
internal sealed partial class OracleRuleTable
{
    public const string FileName = "oracle-differences.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public OracleRuleTable(IReadOnlyList<OracleRule> rules)
    {
        foreach (var rule in rules)
        {
            if (!Kebab().IsMatch(rule.Id) || !Kebab().IsMatch(rule.Divergence))
            {
                throw new FormatException($"Rule '{rule.Id}': the id and divergence '{rule.Divergence}' must be kebab-case.");
            }

            if (rule.Members.Count == 0 || rule.Changes.Count == 0 || string.IsNullOrWhiteSpace(rule.Note))
            {
                throw new FormatException($"Rule '{rule.Id}' needs at least one member, one change and a note.");
            }

            foreach (var member in rule.Members)
            {
                OracleMember.Validate(member);
            }

            if (rule.Where is not null && !OraclePredicates.Names.Contains(rule.Where))
            {
                throw new FormatException($"Rule '{rule.Id}' names the unknown condition '{rule.Where}'.");
            }
        }

        var repeated = rules.GroupBy(rule => rule.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        Rules = repeated is null ? rules : throw new FormatException($"The rule id '{repeated.Key}' is used more than once.");
    }

    public IReadOnlyList<OracleRule> Rules { get; }

    /// <summary>Reads the committed table from the test output directory.</summary>
    public static OracleRuleTable Load() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Oracle", FileName)));

    public static OracleRuleTable Parse(string json) =>
        new(JsonSerializer.Deserialize<Document>(json, SerializerOptions)?.Rules ?? throw new FormatException("The rule table is empty."));

    /// <summary>Returns a table without the rule <paramref name="id"/>.</summary>
    public OracleRuleTable Without(string id) => new([.. Rules.Where(rule => rule.Id != id)]);

    /// <summary>Returns the rules that classify <paramref name="difference"/>; exactly one is expected.</summary>
    public OracleRule[] Classify(OracleDifference difference) => [.. Rules.Where(rule => rule.Matches(difference))];

    /// <summary>Explains why <paramref name="difference"/> is not classified by exactly one rule.</summary>
    public string Explain(OracleDifference difference)
    {
        var matching = Classify(difference);
        if (matching.Length > 1)
        {
            return $"classified by {matching.Length} rules ({string.Join(", ", matching.Select(rule => rule.Id))}); rules must not overlap";
        }

        if (difference.AqlPath is null)
        {
            return "no rule classifies document members";
        }

        var covering = Rules.Where(rule => rule.Covers(difference)).ToArray();
        return covering.Length == 0
            ? $"no rule covers member '{difference.Member}' with change {difference.Change}"
            : "no rule matched: " + string.Join("; ", covering.Select(rule => $"'{rule.Id}' covers the member but its condition '{rule.Where}' is false"));
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Kebab();

    private sealed record Document(
        [property: JsonPropertyName("$comment")] string Comment,
        IReadOnlyList<OracleRule> Rules);
}
