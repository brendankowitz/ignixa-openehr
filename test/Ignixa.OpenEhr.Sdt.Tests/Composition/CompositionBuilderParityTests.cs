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
/// corpus (every CNF <c>valid_templates</c> OPT, Blood Pressure and the KDS lab report) deterministic instances are built
/// through Paths' public <see cref="CompositionBuilder"/>: every locatable node the web template exposes is bound and
/// every element gets one of the four null flavours in turn; mandatory values the builder reports missing are then
/// supplied, an alternative the template admits only one at a time gets an instance of its own, and a node the builder
/// cannot express in any instance is skipped against a pinned list. Sdt writes each instance as FLAT and reads it back.
/// Sdt must derive every identity itself, so the FLAT holds no <c>_name</c>, no archetype details and no fragment of a
/// structure, and every locatable of the read graph has the builder's node id, archetype details and name, every
/// element its whole null flavour, and every attribute is present on both sides or on neither.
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

    /// <summary>The openEHR null flavours, given to the elements in turn so that every code is written and compared.</summary>
    private static readonly (string Code, string Display)[] NullFlavours = [("253", "unknown"), ("271", "no information"), ("272", "masked"), ("273", "not applicable")];

    /// <summary>
    /// Every request the builder builds in no instance, per template (none for a template not listed), with the builder
    /// issue that stops it: only what it does build is compared. Two alternatives the builder cannot tell apart by RM type
    /// (KDS specimen adequacy); a single-occurrence item two template nodes share (imaging specimen preparation); every
    /// node of an action whose transition the template leaves unconstrained; and a structure no constraint lets the
    /// builder create: vital signs' 24-hour average blood pressure event, whose template constrains only its width and
    /// math function, and clinical_content_validation's entries, whose mandatory data and description the template
    /// constrains by node id only (one has an element too, at0005, which has no term to name it by). The web template retains nothing below those structures either, so Sdt has no field
    /// route into them and a fragment would carry, not derive, their identity.
    /// </summary>
    private static readonly Dictionary<string, string[]> Skips = new(StringComparer.Ordinal)
    {
        ["cnf/valid_templates/all_types/ehrn_vital_signs.v2.opt"] =
        [
            "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.blood_pressure.v2]/data[at0001]/events[at1042] (Mandatory attribute 'data' of INTERVAL_EVENT<ITEM_STRUCTURE> is missing.)",
        ],
        ["cnf/valid_templates/cache/case.opt"] =
        [
            "/content[openEHR-EHR-OBSERVATION.imaging_exam_result.v0]/protocol[at0025]/items[openEHR-EHR-CLUSTER.specimen_preparation.v0]/items[at0086]/items[at0084] (The requested occurrence would exceed the allowed count for 'items'.)",
        ],
        ["cnf/valid_templates/cache/case2.opt"] =
        [
            "/content[openEHR-EHR-OBSERVATION.imaging_exam_result.v0]/protocol[at0025]/items[openEHR-EHR-CLUSTER.specimen_preparation.v0]/items[at0086]/items[at0084] (The requested occurrence would exceed the allowed count for 'items'.)",
        ],
        ["cnf/valid_templates/minimal/minimal_action_2_with_proportion_is_integral.opt"] =
        [
            "/content[openEHR-EHR-ACTION.minimal_2.v1]/description[at0001]/items[at0002] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
            "/content[openEHR-EHR-ACTION.minimal_2.v1] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
        ],
        ["cnf/valid_templates/minimal/minimal_action_2.es.opt"] =
        [
            "/content[openEHR-EHR-ACTION.minimal_2.v1]/description[at0001]/items[at0002] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
            "/content[openEHR-EHR-ACTION.minimal_2.v1] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
        ],
        ["cnf/valid_templates/minimal/minimal_action_2.opt"] =
        [
            "/content[openEHR-EHR-ACTION.minimal_2.v1]/description[at0001]/items[at0002] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
            "/content[openEHR-EHR-ACTION.minimal_2.v1] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
        ],
        ["cnf/valid_templates/validation/clinical_content_validation.opt"] =
        [
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v0]/data[at0001]/item[at0005] (Attribute 'name' is not a writable attribute on this RM owner.)",
            "/content[openEHR-EHR-INSTRUCTION.valiadation_instruction_test.v0]/activities[at0001] (Mandatory attribute 'description' of ACTIVITY is missing.)",
            "/content[openEHR-EHR-ACTION.validation_action_test.v0] (Mandatory attribute 'ism_transition' of ACTION is missing.)",
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v1] (Mandatory attribute 'data' of EVALUATION is missing.)",
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v0] (Mandatory attribute 'data' of EVALUATION is missing.)",
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v2] (Mandatory attribute 'data' of EVALUATION is missing.)",
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v3] (Mandatory attribute 'data' of EVALUATION is missing.)",
            "/content[openEHR-EHR-EVALUATION.validation_evaliation_test.v3]/data[at0001]/rows[at0004] (Mandatory attribute 'items' of CLUSTER is missing.)",
            "/content[openEHR-EHR-OBSERVATION.validation_observation_test.v0] (Mandatory attribute 'data' of OBSERVATION is missing.)",
        ],
        ["openfhir/KDS_Laborbericht.opt"] =
        [
            "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.specimen.v1]/items[at0041,'Adequacy for testing'] (Supply a concrete RM type hint selecting exactly one of these template alternatives: ELEMENT, ELEMENT.)",
            "/content[openEHR-EHR-OBSERVATION.laboratory_test_result.v1]/data[at0001]/events[at0002]/data[at0003]/items[openEHR-EHR-CLUSTER.specimen.v1]/items[at0041,'Adequacy for testing'] (Supply a concrete RM type hint selecting exactly one of these template alternatives: ELEMENT, ELEMENT.)",
        ],
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void GivenAnInstanceBuiltByTheCompositionBuilder_WhenWrittenAndReadBySdt_ThenEveryLocatableHasTheSameIdentity(string opt)
    {
        OperationalTemplate source = OptFixtures.Load(opt);
        WebTemplate template = Template(opt);
        (List<Rm.Composition> instances, List<string> skipped, string? limit) = Build(source, template);
        if (BuilderLimits.TryGetValue(opt, out string? documented))
        {
            limit.ShouldBe(documented);
        }

        output.WriteLine($"{opt}: {instances.Count} instances, {instances.Sum(Locatables)} locatables, {skipped.Count} skipped");
        foreach (string skip in skipped)
        {
            output.WriteLine("  skipped " + skip);
        }

        skipped.ShouldBe(Skips.GetValueOrDefault(opt) ?? []);
        foreach (Rm.Composition built in instances)
        {
            string flat = WriteFlat(template, built);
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
        }

        if (limit is null)
        {
            instances.Sum(Locatables).ShouldBeGreaterThan(1);
        }
    }

    /// <summary>
    /// Builds the instances: one with every request the builder accepts together, then one for each alternative the
    /// template admits only one at a time (a request refused because it would exceed an allowed count), with the requests
    /// below it. Each locatable node is bound and each element gets a null flavour; missing mandatory values are supplied
    /// in rounds. Returns the requests no instance builds, with the builder's reason.
    /// </summary>
    private static (List<Rm.Composition> Instances, List<string> Skipped, string? Limit) Build(OperationalTemplate source, WebTemplate template)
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
                (string code, string display) = NullFlavours[elements.Count % NullFlavours.Length];
                elements.Add(new Request(element, "null_flavour", new DvCodedText { Value = display, DefiningCode = Phrase("openehr", code) }));
            }
            else if (node.Kind == WebTemplateNodeKind.Archetyped && RmTypeRegistry.TryGet(node.RmType, out RmTypeInfo? info) && info.Conforms("LOCATABLE"))
            {
                locatables.Add(new Request(node.AqlPath, null, null));
            }
        }

        List<Request> candidates = [.. elements, .. locatables];
        (Rm.Composition? first, List<Request> built, List<(Request Request, string Reason)> refused, string? issue) = BuildOne(source, context, candidates);
        if (first is null)
        {
            return ([], [], issue);
        }

        var instances = new List<Rm.Composition> { first };
        var covered = new HashSet<Request>(built, ReferenceEqualityComparer.Instance);
        foreach ((Request request, string reason) in refused)
        {
            if (covered.Contains(request) || !reason.Contains("would exceed the allowed count", StringComparison.Ordinal))
            {
                continue;
            }

            List<Request> own = [request, .. candidates.Where(candidate => !covered.Contains(candidate) && candidate.Path.StartsWith(request.Path + "/", StringComparison.Ordinal))];
            (Rm.Composition? alone, List<Request> builtAlone, _, _) = BuildOne(source, context, own);
            if (alone is not null && builtAlone.Contains(request, ReferenceEqualityComparer.Instance))
            {
                instances.Add(alone);
                covered.UnionWith(builtAlone);
            }
        }

        List<string> skipped = [.. refused.Where(entry => !covered.Contains(entry.Request)).Select(entry => $"{entry.Request.Path} ({entry.Reason})")];
        return (instances, skipped, Limit(skipped));
    }

    /// <summary>
    /// Builds one instance from <paramref name="candidates"/>: all together, else each added in turn when the builder
    /// accepts it with the requests accepted so far. Returns the instance (or the issue that left none), the candidates
    /// it holds and those refused with the builder's first issue.
    /// </summary>
    private static (Rm.Composition? Composition, List<Request> Built, List<(Request Request, string Reason)> Refused, string? Issue) BuildOne(
        OperationalTemplate source, ConstructionContext context, List<Request> candidates)
    {
        if (Finalize(source, context, candidates, out _).Composition is { } whole)
        {
            return (whole, candidates, [], null);
        }

        var accepted = new List<Request>();
        var built = new List<Request>();
        var refused = new List<(Request Request, string Reason)>();
        foreach (Request candidate in candidates)
        {
            BuildResult result = Finalize(source, context, [.. accepted, candidate], out List<Request> withFills);
            if (result.Composition is not null)
            {
                accepted = withFills;
                built.Add(candidate);
            }
            else
            {
                refused.Add((candidate, result.Issues.FirstOrDefault()?.Message ?? string.Empty));
            }
        }

        BuildResult final = Finalize(source, context, accepted, out _);
        return (final.Composition, built, refused, final.Composition is null ? final.Issues[0].Message : null);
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
                if (MissingMandatory().Match(issue.Message) is { Success: true } missing && issue.Path.LastIndexOf('/', StringComparison.Ordinal) is var slash and > 0)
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
    /// A placeholder write for a mandatory attribute: a value of its registered type (an interval event's facets: one
    /// hour, the mean); <see langword="null"/> for a structure, which the element writes below it create.
    /// </summary>
    private static (string Relative, object Value)? Dummy(string owner, string attribute)
    {
        string? type = RmTypeRegistry.TryGet(owner, out RmTypeInfo? info) ? info.FindAttribute(attribute)?.RmTypeName : null;
        object? value = (attribute, type) switch
        {
            ("math_function", _) => new DvCodedText { Value = "mean", DefiningCode = Phrase("openehr", "146") },
            (_, "DV_DURATION") => new DvDuration { Value = "PT1H" },
            (_, "DV_DATE_TIME") => new DvDateTime { Value = Time },
            (_, "DV_TEXT") => new DvText { Value = "parity" },
            (_, "DV_CODED_TEXT") => new DvCodedText { Value = "parity", DefiningCode = Phrase("local", "at9999") },
            (_, "DV_PARSABLE") => new DvParsable { Value = "P1D", Formalism = "timing" },
            (_, "String") => "/.*/",
            _ => null,
        };
        return value is null ? null : (attribute, value);
    }

    private static DvCodedText Category(WebTemplate template)
    {
        WebTemplateInputValue? listed = template.Tree.Children.FirstOrDefault(child => child.Id == "category")?.Inputs.FirstOrDefault(input => input.Suffix == "code")?.List is [var first, ..] ? first : null;
        return listed is { Value: "431" } ? new DvCodedText { Value = "persistent", DefiningCode = Phrase("openehr", "431") } : new DvCodedText { Value = "event", DefiningCode = Phrase("openehr", "433") };
    }

    /// <summary>
    /// Compares the identity of every locatable and the whole null flavour of every element, walking both graphs in step
    /// through locatables, event contexts and ISM transitions; every registered attribute must be present on both sides
    /// or on neither (an empty list counting as absent).
    /// </summary>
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
            Same(Json(element.NullFlavour), Json(readElement.NullFlavour), path + " null_flavour", differences);
        }

        RmTypeInfo info = RmTypeRegistry.TryGetByClrType(built.GetType(), out RmTypeInfo? registered) ? registered : throw new InvalidOperationException();
        foreach (RmAttributeInfo attribute in info.Attributes)
        {
            object? left = attribute.Get(built);
            object? right = attribute.Get(read);
            if (IsPresent(left) != IsPresent(right))
            {
                differences.Add($"{path}{attribute.Name}: builder {(IsPresent(left) ? "present" : "absent")}, sdt {(IsPresent(right) ? "present" : "absent")}");
            }
            else if (left is IList leftList && right is IList rightList)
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
            else if (left is Locatable or EventContext or IsmTransition)
            {
                Compare(left, right!, $"{path}{attribute.Name}/", differences);
            }
        }
    }

    private static bool IsPresent(object? member) => member is not null and not ICollection { Count: 0 };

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
