// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Ignixa.OpenEhr.Templates;
using Xunit.Abstractions;
using CodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// The parity gate of decision 1a (design section 11, option A): Sdt restates the LOCATABLE identity rules
/// (archetype_node_id, ARCHETYPED, names) and the null flavour set instead of calling Paths. For every template of the
/// corpus (every CNF <c>valid_templates</c> OPT, Blood Pressure and the KDS lab report) a deterministic instance is built
/// through Paths' public <see cref="CompositionBuilder"/>: every locatable node the web template exposes is bound and
/// every element gets the null flavour <c>271</c>; mandatory values the builder reports missing are then supplied, and
/// a node the builder cannot express is skipped (and listed). Sdt writes the instance as FLAT and reads it back. Sdt must
/// derive every identity itself, so the FLAT holds no <c>_name</c>, no archetype details and no fragment of a structure,
/// and every locatable of the read graph has the builder's node id, archetype details and name, and every element its
/// null flavour code.
/// </summary>
public partial class CompositionBuilderParityTests(ITestOutputHelper output)
{
    private const string Time = "2021-01-01T10:00:00Z";

    public static TheoryData<string> Corpus
    {
        get
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "cnf", "valid_templates");
            var corpus = new TheoryData<string>();
            foreach (string file in Directory.EnumerateFiles(directory, "*.opt", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                corpus.Add("cnf/" + Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "cnf"), file).Replace('\\', '/'));
            }

            corpus.Add(OptFixtures.BloodPressure);
            corpus.Add(OptFixtures.KdsLaborbericht);
            return corpus;
        }
    }

    [Fact]
    public void GivenTheCorpus_ThenItIsEveryValidCnfTemplateAndTheTwoOpenFhirTemplates() =>
        Corpus.Count.ShouldBe(34);

    /// <summary>
    /// Templates the composition builder cannot express beyond the composition, each with the builder issue that shows it:
    /// only what it does build is compared.
    /// </summary>
    private static readonly Dictionary<string, string> BuilderLimits = new(StringComparer.Ordinal)
    {
        // The template leaves ACTION.ism_transition unconstrained; the builder admits no write below an undeclared
        // structure, so no ACTION can be finalized and only the composition is compared.
        ["cnf/valid_templates/minimal/minimal_action_2.opt"] = "Mandatory attribute 'ism_transition' of ACTION is missing.",
        ["cnf/valid_templates/minimal/minimal_action_2.es.opt"] = "Mandatory attribute 'ism_transition' of ACTION is missing.",
        ["cnf/valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt"] = "Mandatory attribute 'ism_transition' of ACTION is missing.",

        // The composition lists several names and the builder takes no name/value predicate for the root: it builds nothing.
        ["cnf/valid_templates/removed_optional_elements/minimal_action_removed_language.opt"] =
            "The node has no unambiguous name. Use a name/value predicate to select an admitted name when the template lists multiple names.",
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void GivenAnInstanceBuiltByTheCompositionBuilder_WhenWrittenAndReadBySdt_ThenEveryLocatableHasTheSameIdentity(string opt)
    {
        OperationalTemplate source = OptFixtures.Load(opt);
        WebTemplate template = Template(opt);
        (Rm.Composition? built, List<string> skipped, string? limit) = Build(source, template);
        if (BuilderLimits.TryGetValue(opt, out string? documented))
        {
            limit.ShouldBe(documented);
        }

        if (built is null)
        {
            output.WriteLine($"{opt}: the builder builds nothing ({limit})");
            return;
        }

        output.WriteLine($"{opt}: {Locatables(built)} locatables, {skipped.Count} skipped");
        foreach (string skip in skipped)
        {
            output.WriteLine("  skipped " + skip);
        }

        string flat = WriteFlat(template, built);
        if (opt.Contains("clinical_content", StringComparison.Ordinal)) { output.WriteLine(OpenEhrJson.Serialize(built)); output.WriteLine(flat); }
        string[] keys = CompositionWriteTests.Keys(flat);
        keys.Where(key => key.Contains("_archetype_details", StringComparison.Ordinal)).ShouldBeEmpty("Sdt must derive archetype details");
        // A name is written only to mark an occurrence present that has no other field (an empty section), never beside one.
        keys.Where(key => key.Contains("/_name", StringComparison.Ordinal)
                && keys.Any(other => other != key && other.StartsWith(key[..key.IndexOf("/_name", StringComparison.Ordinal)] + "/", StringComparison.Ordinal) && !other.Contains("/_name", StringComparison.Ordinal)))
            .ShouldBeEmpty("Sdt must derive names");
        keys.Where(key => key.EndsWith("|raw", StringComparison.Ordinal)).ShouldBeEmpty("Sdt must not need a fragment for a built instance");
        Rm.Composition read = ReadFlat(template, flat).Accepted();

        var differences = new List<string>();
        Compare(built, read, "/", differences);
        differences.ShouldBeEmpty();
        if (limit is null)
        {
            Locatables(built).ShouldBeGreaterThan(1);
        }
    }

    /// <summary>
    /// Builds the instance, or fails listing the builder's issues. Each locatable node is bound and each element gets the
    /// null flavour; missing mandatory values are supplied in rounds; a request the builder refuses is skipped.
    /// </summary>
    private static (Rm.Composition? Composition, List<string> Skipped, string? Limit) Build(OperationalTemplate source, WebTemplate template)
    {
        var context = new ConstructionContext(
            new PartyIdentified { Name = "Parity" },
            new PartySelf(),
            Phrase("ISO_639-1", template.DefaultLanguage),
            Phrase("ISO_3166-1", "US"),
            Category(template),
            new DvDateTime { Value = Time },
            new DvCodedText { Value = "other care", DefiningCode = Phrase("openehr", "238") },
            source.TemplateId)
        {
            DefaultEncoding = Phrase("IANA_character-sets", "UTF-8"),
        };

        // Elements first: each creates its ancestors, so a locatable without elements of its own is tried after them.
        var elements = new List<Request>();
        var locatables = new List<Request>();
        foreach (WebTemplateNode node in template.Tree.SelfAndDescendants().Skip(1))
        {
            if (node.Max == 0 || node.AqlPath.Length == 0)
            {
                continue;
            }

            if (node.Kind == WebTemplateNodeKind.ElementValue || node.RmType == "ELEMENT")
            {
                // An element-value node is the element and its value: its path may name the value.
                string element = node.AqlPath.EndsWith("/value", StringComparison.Ordinal) ? node.AqlPath[..^"/value".Length] : node.AqlPath;
                elements.Add(new Request(element, "null_flavour", new DvCodedText { Value = "no information", DefiningCode = Phrase("openehr", "271") }));
            }
            else if (node.Kind == WebTemplateNodeKind.Archetyped && RmTypeRegistry.TryGet(node.RmType, out RmTypeInfo? info) && info.Conforms("LOCATABLE"))
            {
                locatables.Add(new Request(node.AqlPath, null, null));
            }
        }

        List<Request> candidates = [.. elements, .. locatables];

        var accepted = new List<Request>();
        var skipped = new List<string>();
        BuildResult all = Finalize(source, context, candidates, out List<Request> filled);
        if (all.Composition is { } whole)
        {
            return (whole, skipped, null);
        }

        foreach (Request candidate in candidates)
        {
            List<Request> trial = [.. accepted, candidate];
            BuildResult result = Finalize(source, context, trial, out List<Request> withFills);
            if (result.Composition is not null)
            {
                accepted = withFills;
            }
            else
            {
                skipped.Add($"{candidate.Path} ({result.Issues.FirstOrDefault()?.Message})");
            }
        }

        BuildResult final = Finalize(source, context, accepted, out _);
        string? limit = final.Composition is null ? final.Issues[0].Message : Limit(skipped);
        return (final.Composition, skipped, limit);
    }

    /// <summary>The builder issue that stopped every entry candidate, when no entry could be built at all.</summary>
    private static string? Limit(List<string> skipped) =>
        skipped.Count > 0 && skipped.All(skip => skip.EndsWith("(Mandatory attribute 'ism_transition' of ACTION is missing.)", StringComparison.Ordinal))
            ? "Mandatory attribute 'ism_transition' of ACTION is missing."
            : null;

    /// <summary>Finalizes <paramref name="requests"/>, supplying in rounds each mandatory value the builder reports missing.</summary>
    private static BuildResult Finalize(OperationalTemplate source, ConstructionContext context, List<Request> requests, out List<Request> withFills)
    {
        withFills = [.. requests];
        BuildResult result = Run(source, context, withFills);
        for (int round = 0; round < 8 && result.Composition is null; round++)
        {
            var fills = new List<Request>();
            bool hinted = false;
            foreach (BuildIssue issue in result.Issues)
            {
                if (MissingMandatory().Match(issue.Message) is { Success: true } missing && issue.Path.LastIndexOf('/') is var slash and > 0)
                {
                    string owner = issue.Path[..slash];
                    if (missing.Groups["attribute"].Value == "ism_transition"
                        && source.FindByPath(owner + "/ism_transition").FirstOrDefault(transition => transition.NodeId is not null) is { NodeId: { } transitionId })
                    {
                        // An action's transition, bound through its node id: the web template merges the transitions into one path.
                        fills.Add(new Request($"{owner}/ism_transition[{transitionId}]", "current_state", new DvCodedText { Value = "completed", DefiningCode = Phrase("openehr", "532") }));
                    }
                    else if (Dummy(missing.Groups["owner"].Value, missing.Groups["attribute"].Value) is { } fill)
                    {
                        fills.Add(new Request(owner, fill.Relative, fill.Value));
                    }
                }
                else if (issue.Message.StartsWith("Supply a concrete RM type hint", StringComparison.Ordinal) && issue.Message.Contains("EVENT<", StringComparison.Ordinal))
                {
                    // The template constrains an abstract EVENT: a point event, as Sdt materializes one without interval facets.
                    for (int index = 0; index < withFills.Count; index++)
                    {
                        if (withFills[index].Path.StartsWith(issue.Path, StringComparison.Ordinal) && withFills[index].Relative is not null && withFills[index].Hint is null)
                        {
                            withFills[index] = withFills[index] with { Hint = "POINT_EVENT" };
                            hinted = true;
                        }
                    }
                }
            }

            if (fills.Count == 0 && !hinted)
            {
                break;
            }

            withFills.AddRange(fills);
            result = Run(source, context, withFills);
        }

        return result;
    }

    private static BuildResult Run(OperationalTemplate source, ConstructionContext context, List<Request> requests)
    {
        var builder = new CompositionBuilder(source, context);
        var handles = new Dictionary<string, OccurrenceHandle>(StringComparer.Ordinal);
        foreach (Request request in requests)
        {
            if (ArchetypePath.Parse(request.Path).Path is not { } path)
            {
                continue;
            }

            if (!handles.TryGetValue(request.Path, out OccurrenceHandle? handle))
            {
                handles[request.Path] = handle = builder.Bind(path);
            }

            if (request.Relative is { } relative)
            {
                builder.SetValue(handle, ArchetypePath.Parse(relative).Path!, request.Value, request.Hint);
            }
        }

        return builder.Finalize();
    }

    /// <summary>
    /// A placeholder write for a mandatory attribute: a value of its registered type; <see langword="null"/> for a
    /// structure, which the element writes below it create.
    /// </summary>
    private static (string Relative, object Value)? Dummy(string owner, string attribute)
    {
        string? type = RmTypeRegistry.TryGet(owner, out RmTypeInfo? info) ? info.FindAttribute(attribute)?.RmTypeName : null;
        object? value = type switch
        {
            "DV_DATE_TIME" => new DvDateTime { Value = Time },
            "DV_TEXT" => new DvText { Value = "parity" },
            "DV_CODED_TEXT" => new DvCodedText { Value = "parity", DefiningCode = Phrase("local", "at9999") },
            "DV_PARSABLE" => new DvParsable { Value = "P1D", Formalism = "timing" },
            "String" => "/.*/",
            _ => null,
        };
        return value is null ? null : (attribute, value);
    }

    private static DvCodedText Category(WebTemplate template)
    {
        WebTemplateInputValue? listed = template.Tree.Children.FirstOrDefault(child => child.Id == "category")?.Inputs.FirstOrDefault(input => input.Suffix == "code")?.List is [var first, ..] ? first : null;
        return listed is { Value: "431" } ? new DvCodedText { Value = "persistent", DefiningCode = Phrase("openehr", "431") } : new DvCodedText { Value = "event", DefiningCode = Phrase("openehr", "433") };
    }

    /// <summary>Compares the identity of every locatable and the null flavour of every element, walking both graphs in step.</summary>
    private static void Compare(object built, object read, string path, List<string> differences)
    {
        if (built.GetType() != read.GetType())
        {
            differences.Add($"{path}: type {built.GetType().Name} vs {read.GetType().Name}");
            return;
        }

        if (built is Locatable expected && read is Locatable actual)
        {
            Same(expected.ArchetypeNodeId, actual.ArchetypeNodeId, path + " archetype_node_id", differences);
            Same(Json(expected.ArchetypeDetails), Json(actual.ArchetypeDetails), path + " archetype_details", differences);
            Same(Json(expected.Name), Json(actual.Name), path + " name", differences);
        }

        if (built is Element element && read is Element readElement)
        {
            Same(element.NullFlavour?.DefiningCode?.CodeString, readElement.NullFlavour?.DefiningCode?.CodeString, path + " null_flavour", differences);
        }

        RmTypeInfo info = RmTypeRegistry.TryGetByClrType(built.GetType(), out RmTypeInfo? registered) ? registered : throw new InvalidOperationException();
        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            object? left = attribute.Get(built);
            object? right = attribute.Get(read);
            if (left is IList leftList && right is IList rightList)
            {
                if (leftList.Count != rightList.Count)
                {
                    differences.Add($"{path}{attribute.Name}: {leftList.Count} vs {rightList.Count} elements");
                    continue;
                }

                for (int index = 0; index < leftList.Count; index++)
                {
                    if (leftList[index] is Locatable && rightList[index] is { } item)
                    {
                        Compare(leftList[index]!, item, $"{path}{attribute.Name}[{index}]/", differences);
                    }
                }
            }
            else if (left is Locatable or EventContext or IsmTransition && right is not null)
            {
                Compare(left!, right, $"{path}{attribute.Name}/", differences);
            }
            else if ((left is Locatable) != (right is Locatable))
            {
                differences.Add($"{path}{attribute.Name}: presence differs");
            }
        }
    }

    private static int Locatables(object root)
    {
        int count = 0;
        var pending = new Stack<object>([root]);
        while (pending.TryPop(out object? current))
        {
            count += current is Locatable ? 1 : 0;
            if (!RmTypeRegistry.TryGetByClrType(current.GetType(), out RmTypeInfo? info))
            {
                continue;
            }

            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                switch (attribute.Get(current))
                {
                    case IList list:
                        foreach (object? item in list)
                        {
                            if (item is Locatable)
                            {
                                pending.Push(item);
                            }
                        }

                        break;
                    case Locatable or EventContext or IsmTransition:
                        pending.Push(attribute.Get(current)!);
                        break;
                }
            }
        }

        return count;
    }

    private static void Same(string? expected, string? actual, string what, List<string> differences)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            differences.Add($"{what}: builder {expected ?? "null"}, sdt {actual ?? "null"}");
        }
    }

    private static string? Json(object? value) => value is null ? null : OpenEhrJson.Serialize(value);

    private static CodePhrase Phrase(string terminology, string code) => new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    [GeneratedRegex("^Mandatory attribute '(?<attribute>[a-z_]+)' of (?<owner>[A-Z_]+)(<[^>]*>)? is missing\\.$")]
    private static partial Regex MissingMandatory();

    /// <summary>One request of the instance: a binding of <paramref name="Path"/>, with a write of <paramref name="Value"/> at <paramref name="Relative"/>.</summary>
    private sealed record Request(string Path, string? Relative, object? Value, string? Hint = null);
}
