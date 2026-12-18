// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Sdt.Tests.Oracle;

/// <summary>
/// The committed table <c>Oracle/composition-differences.json</c>: the rules that classify every canonical difference
/// between a composition read from an EHRbase FLAT or STRUCTURED capture and EHRbase's canonical readback of the same
/// case. Every difference must be classified by exactly one rule.
/// </summary>
internal sealed partial class CompositionOracleRuleTable
{
    public const string FileName = "composition-differences.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public CompositionOracleRuleTable(IReadOnlyList<CompositionOracleRule> rules)
    {
        foreach (var rule in rules)
        {
            if (!Kebab().IsMatch(rule.Id))
            {
                throw new FormatException($"Rule '{rule.Id}': the id must be kebab-case.");
            }

            if (rule.Stacks.Count == 0 || rule.Formats.Count == 0 || rule.Changes.Count == 0 || string.IsNullOrWhiteSpace(rule.OwnerType)
                || string.IsNullOrWhiteSpace(rule.RelativeMember) || string.IsNullOrWhiteSpace(rule.Note))
            {
                throw new FormatException($"Rule '{rule.Id}' needs stacks, formats, changes, an owner type, a relative member and a note.");
            }

            if (!CompositionOraclePredicates.Names.Contains(rule.Predicate))
            {
                throw new FormatException($"Rule '{rule.Id}' names the unknown predicate '{rule.Predicate}'.");
            }

            string[] scopes = [.. rule.Stacks.SelectMany(stack => rule.Formats.Select(format => CompositionOracleRule.Scope(stack, format))).Order(StringComparer.Ordinal)];
            if (!scopes.SequenceEqual(rule.ExpectedHits.Keys.Order(StringComparer.Ordinal)))
            {
                throw new FormatException($"Rule '{rule.Id}' must pin expectedHits for exactly its scopes: {string.Join(", ", scopes)}.");
            }
        }

        var repeated = rules.GroupBy(rule => rule.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        Rules = repeated is null ? rules : throw new FormatException($"The rule id '{repeated.Key}' is used more than once.");
    }

    public IReadOnlyList<CompositionOracleRule> Rules { get; }

    /// <summary>Reads the committed table from the test output directory.</summary>
    public static CompositionOracleRuleTable Load() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Oracle", FileName)));

    public static CompositionOracleRuleTable Parse(string json) =>
        new(JsonSerializer.Deserialize<Document>(json, SerializerOptions)?.Rules ?? throw new FormatException("The rule table is empty."));

    /// <summary>Returns a table without the rule <paramref name="id"/>.</summary>
    public CompositionOracleRuleTable Without(string id) => new([.. Rules.Where(rule => rule.Id != id)]);

    /// <summary>Returns the rules that classify <paramref name="difference"/>; exactly one is expected.</summary>
    public CompositionOracleRule[] Classify(CompositionDifference difference) => [.. Rules.Where(rule => rule.Matches(difference))];

    /// <summary>Explains why <paramref name="difference"/> is not classified by exactly one rule, naming the candidate rules.</summary>
    public string Explain(CompositionDifference difference)
    {
        var matching = Classify(difference);
        if (matching.Length > 1)
        {
            return $"classified by {matching.Length} rules ({string.Join(", ", matching.Select(rule => rule.Id))}); rules must not overlap";
        }

        var covering = Rules.Where(rule => rule.Covers(difference)).ToArray();
        return covering.Length == 0
            ? $"no rule covers member '{difference.Steps[^1].Attribute}' of {difference.OwnerType} with change {difference.Change}; candidate rules: none"
            : "candidate rules: " + string.Join("; ", covering.Select(rule => $"'{rule.Id}' (its predicate '{rule.Predicate}' is false)"));
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Kebab();

    private sealed record Document(
        [property: JsonPropertyName("$comment")] string Comment,
        IReadOnlyList<CompositionOracleRule> Rules);
}
