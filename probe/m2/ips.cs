// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

#:package Ignixa.PackageManagement
#:package Ignixa.Validation

// A file-based app is set up for native AOT, which turns reflection in System.Text.Json off. Ignixa.Validation then skips rules
// without an error (seen with fixed values and minimum counts), so its results would be wrong here.
#:property PublishAot=false

// CA1303: the output is a report in English and is not localized.
#:property NoWarn=$(NoWarn);CA1303

// Observes what Ignixa.Validation accepts and catches with the published IPS package, for ADR 2613, M2.
//   dotnet run probe/m2/ips.cs -- <package.tgz>
// It validates every document Bundle among the package's examples, then changed copies of one of them, each with one defect:
// once as published (only the Bundle declares its profile) and once with the IPS profile declared on each entry too.
// A defect is caught, missed, or not checked because the validator says that it did not enforce the rule the defect breaks.
// "Missed" and errors on a published example are findings, not failures. Exit code other than 0: the package holds no
// profile, or no document that every change applies to, or the package could not be read, or a validation threw.

using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.Abstractions;
using Ignixa.PackageManagement.Infrastructure;
using Ignixa.PackageManagement.Models;
using Ignixa.Serialization;
using Ignixa.Specification.Generated;
using Ignixa.Validation;
using Ignixa.Validation.Abstractions;
using Ignixa.Validation.Schema;
using Ignixa.Validation.Services;
using Microsoft.Extensions.Logging.Abstractions;

if (args.Length != 1)
{
    await Console.Error.WriteLineAsync("usage: ips.cs <package.tgz>");
    return 2;
}

const string Allergies = "48765-2";
const string Medications = "10160-0";
const string WrongTarget = "Inside a slice: allergies entry refers to a Condition";

// Element: where the validator has to report the defect. Rule: the element whose rule the defect breaks, which is the list for a
// rule of a slice. Both are nodes of the unchanged document.
(string Name, Func<JsonNode, JsonNode> Element, Func<JsonNode, JsonNode> Rule, Action<JsonNode> Change)[] defects =
[
    ("Base rule: Composition.status missing", d => Composition(d)["status"]!, d => Composition(d)["status"]!, d => Remove(Composition(d), "status")),
    ("Profile minimum: Composition.subject missing", d => Composition(d)["subject"]!, d => Composition(d)["subject"]!, d => Remove(Composition(d), "subject")),
    ("Pattern: Composition.type is not 60591-5", d => Composition(d)["type"]!, d => Composition(d)["type"]!, d => Composition(d)["type"]!["coding"]![0]!["code"] = "11503-0"),
    ("Slice minimum: no allergies section", Sections, Sections, d => Sections(d).Remove(Section(d, Allergies))),
    ("Slice minimum: no medications section", Sections, Sections, d => Sections(d).Remove(Section(d, Medications))),
    ("Slice maximum: two allergies sections", Sections, Sections, d => Sections(d).Add(Section(d, Allergies).DeepClone())),
    ("Inside a slice: allergies section without title", d => Section(d, Allergies)["title"]!, Sections, d => Remove(Section(d, Allergies), "title")),
    (WrongTarget, d => Section(d, Allergies)["entry"]![0]!, Sections, d => Section(d, Allergies)["entry"]![0]!["reference"] = (string)Entry(d, "Condition")["fullUrl"]!),
    ("Bundle slice minimum: no Patient entry", d => d["entry"]!, d => d["entry"]!, d => d["entry"]!.AsArray().Remove(Entry(d, "Patient"))),
    ("Bundle: type is collection", d => d["type"]!, d => d["type"]!, d => d["type"] = "collection"),
    ("Bundle: no identifier", d => d["identifier"]!, d => d["identifier"]!, d => Remove(d, "identifier")),
    ("Entry: AllergyIntolerance without code", d => Entry(d, "AllergyIntolerance")["resource"]!["code"]!, d => Entry(d, "AllergyIntolerance")["resource"]!["code"]!, d => Remove(Entry(d, "AllergyIntolerance")["resource"]!, "code")),
];

// The codes with which Ignixa.Validation 0.6.108 says that it did not check a rule. Without them a defect would read as missed
// although the validator said that it did not look.
HashSet<string> uncheckedCodes =
[
    "slicing-deferred", "profile-not-resolved", "unresolvable-profile", "invariant-not-evaluated", "invariant-not-parsed",
    "validation-nesting-limit", "binding-not-checked", "terminology-unavailable", "terminology-validation-warning",
    "reference-target-unchecked", "reference-target-undeterminable", "reference-target-profile-not-loaded", "reference-target-display-only",
    "extension-definition-unchecked", "extension-definition-not-loaded", "extension-context-unchecked", "extension-slice-not-validated",
];

IReadOnlyList<ExtractedResource> resources;
await using (FileStream package = File.OpenRead(args[0]))
{
    resources = (await new PackageExtractor(NullLogger<PackageExtractor>.Instance).ExtractAsync(package, CancellationToken.None)).Resources;
}

int profiles = resources.Count(resource => resource.ResourceType == "StructureDefinition");
(string PackageName, List<(string Name, JsonNode Document)> examples) = ReadPackage(args[0]);
(string subjectName, JsonNode? subject) = examples.FirstOrDefault(example => defects.All(defect => Applies(defect.Change, example.Document)));
Console.WriteLine($"{PackageName}: {resources.Count} resources, {profiles} profiles, {examples.Count} example documents.\n");
if (profiles == 0 || subject is null)
{
    await Console.Error.WriteLineAsync("The package holds no profile, or no example document that every change applies to.");
    return 1;
}

var core = new R4CoreSchemaProvider();
var provider = new ProfileLayeredSchemaProvider(core, resources);
var terminology = new InMemoryTerminologyService(core.ValueSetProvider, [new PackageValueSetSource(resources)]);
var resolver = new ProfileAwareValidationSchemaResolver(
    new CachedValidationSchemaResolver(new StructureDefinitionSchemaResolver(provider, terminologyService: terminology)));

Console.WriteLine("| Published example | Spec depth | Full depth |\n| --- | --- | --- |");
foreach ((string name, JsonNode document) in examples)
{
    Console.WriteLine($"| {name} | {Accepted(Issues(document, ValidationDepth.Spec))} | {Accepted(Issues(document, ValidationDepth.Full))} |");
}

JsonNode declared = subject.DeepClone();
DeclareProfiles(declared);
Issue[] knownPublished = Issues(subject, ValidationDepth.Full);
Issue[] knownDeclared = Issues(declared, ValidationDepth.Full);
Console.WriteLine($"\n{subjectName} with IPS profiles declared on its entries, full depth: {Accepted(knownDeclared)}.");

JsonNode compositionProfile = Definitions().First(definition => (string?)definition["type"] == "Composition");
JsonNode patterned = declared.DeepClone();
Composition(patterned)["type"] = ProfileElement("Composition.type")["patternCodeableConcept"]!.DeepClone();
Issue[] typeErrors = [.. Issues(patterned, ValidationDepth.Full).Where(issue => issue.IsError && issue.Path.StartsWith(PathOf(Composition(patterned)["type"]!), StringComparison.Ordinal))];
Console.WriteLine($"The same with Composition.type replaced by an exact copy of the profile's own pattern: {(typeErrors.Length == 0 ? "accepted there" : "**rejected there**: " + typeErrors[0])}.");

string[] targets = [.. ProfileElement("Composition.section:sectionAllergies.entry")["type"]!.AsArray()
    .SelectMany(type => type!["targetProfile"]?.AsArray() ?? []).Select(target => ((string)target!).Split('/')[^1].Split('|')[0])];
bool restricted = targets.Length > 0 && !targets.Any(target => target is "Resource" or "Condition");
Console.WriteLine($"Targets the package allows for an allergies entry: {(targets.Length == 0 ? "any" : string.Join(", ", targets))}{(restricted ? string.Empty : "; so the defect with a Condition is left out")}.");

Console.WriteLine($"\nThe defects are made in {subjectName}. Not checked: the validator said that it did not enforce the rule on the element that the defect breaks.");
Console.WriteLine("\n| Defect, full depth | As published | Profiles declared on the entries |\n| --- | --- | --- |");
foreach ((string name, Func<JsonNode, JsonNode> element, Func<JsonNode, JsonNode> rule, Action<JsonNode> change) in defects.Where(defect => restricted || defect.Name != WrongTarget))
{
    Console.WriteLine($"| {name} | {Result(subject, element, rule, change, knownPublished)} | {Result(declared, element, rule, change, knownDeclared)} |");
}

Console.WriteLine("\n| Not an error, unchanged document with profiles declared | Count | First |\n| --- | --- | --- |");
foreach (IGrouping<string, Issue> group in knownDeclared.Where(issue => !issue.IsError).GroupBy(issue => issue.Code).OrderBy(group => group.Key, StringComparer.Ordinal))
{
    Console.WriteLine($"| {group.Key}{(uncheckedCodes.Contains(group.Key) ? " (a rule was not checked)" : string.Empty)} | {group.Count()} | {Cell($"{group.First().Path}: {group.First().Message}")} |");
}

return 0;

Issue[] Issues(JsonNode document, ValidationDepth depth)
{
    IElement element = JsonSourceNodeFactory.Parse(document.ToJsonString()).ToElement(provider);
    var schema = resolver.ResolveForElement(element) ?? throw new InvalidOperationException("no schema for the document");
    return [.. schema.Validate(element, new ValidationSettings { Depth = depth }).Issues
        .Select(issue => new Issue(issue.Severity is IssueSeverity.Error or IssueSeverity.Fatal, issue.Code, issue.Path ?? string.Empty, issue.Message ?? string.Empty)).Distinct()];
}

string Result(JsonNode document, Func<JsonNode, JsonNode> element, Func<JsonNode, JsonNode> rule, Action<JsonNode> change, Issue[] known)
{
    JsonNode node = element(document);
    string path = PathOf(node);
    if (known.FirstOrDefault(issue => issue.IsError && IsAt(issue.Path, path, node is JsonArray)) is { } before)
    {
        return $"not decidable: the unchanged document already fails here ({before.Code})";
    }

    JsonNode changed = document.DeepClone();
    change(changed);
    Issue[] issues = Issues(changed, ValidationDepth.Full);

    // Adding or removing an entry moves the ones after it, so old and new errors are matched without indexes, and by number.
    Issue[] added = [.. issues.Where(issue => issue.IsError).GroupBy(issue => issue.WithoutIndexes)
        .SelectMany(group => group.Skip(known.Count(issue => issue.IsError && issue.WithoutIndexes == group.Key)))];
    if (added.FirstOrDefault(issue => IsAt(Issue.Unindexed(issue.Path), Issue.Unindexed(path), node is JsonArray)) is { } caught)
    {
        return "caught: " + Cell(caught.ToString());
    }

    string unreported = Unreported(issues, path, PathOf(rule(document)));
    return added.Length == 0 ? unreported : $"{unreported}; another error is new: {Cell(added[0].ToString())}";
}

// A skipped rule further up does not name the defect, so it does not excuse a miss. It is only shown with it.
string Unreported(Issue[] issues, string element, string rule)
{
    Issue[] skipped = [.. issues.Where(issue => !issue.IsError
        && (uncheckedCodes.Contains(issue.Code) || issue.Message.Contains("could not be evaluated", StringComparison.Ordinal)))];
    if (skipped.FirstOrDefault(issue => issue.Path == element || issue.Path == rule) is { } own)
    {
        return $"**not checked** ({own.Code} at {own.Path})";
    }

    Issue? above = skipped.Where(issue => IsAt(rule, issue.Path, exact: false)).MaxBy(issue => issue.Path.Length);
    return above is null ? "**missed**" : $"**missed**; a rule above it was also not enforced ({above.Code} at {above.Path})";
}

// A rule on a list is reported at the list itself; an error inside one of its items is about something else.
static bool IsAt(string path, string element, bool exact) =>
    path == element || (!exact && (path.StartsWith(element + ".", StringComparison.Ordinal) || path.StartsWith(element + "[", StringComparison.Ordinal)));

static string PathOf(JsonNode node) => "Bundle" + node.GetPath()[1..];

IEnumerable<JsonNode> Definitions() => resources.Where(resource => resource.ResourceType == "StructureDefinition")
    .Select(resource => JsonNode.Parse(resource.ResourceJson)!).Where(definition => (string?)definition["derivation"] == "constraint");

JsonNode ProfileElement(string id) => compositionProfile["snapshot"]!["element"]!.AsArray().First(element => (string?)element!["id"] == id)!;

// Only for the types with exactly one profile in the package: for the others (Observation) the right one depends on the content.
void DeclareProfiles(JsonNode document)
{
    Dictionary<string, string> profileOf = Definitions()
        .GroupBy(definition => (string)definition["type"]!, definition => (string)definition["url"]!)
        .Where(group => group.Count() == 1)
        .ToDictionary(group => group.Key, group => group.Single());
    foreach (JsonNode? entry in document["entry"]!.AsArray())
    {
        JsonNode resource = entry!["resource"]!;
        if (profileOf.TryGetValue((string)resource["resourceType"]!, out string? profile))
        {
            resource["meta"] = new JsonObject { ["profile"] = new JsonArray(JsonValue.Create(profile)) };
        }
    }
}

string Accepted(Issue[] issues)
{
    Issue[] errors = [.. issues.Where(issue => issue.IsError)];
    string[] skipped = [.. issues.Select(issue => issue.Code).Where(uncheckedCodes.Contains).Distinct().Order(StringComparer.Ordinal)];
    return (errors.Length == 0 ? "accepted" : $"**errors: {errors.Length}**, first: {Cell(errors[0].ToString())}")
        + (skipped.Length == 0 ? string.Empty : $"; not checked: {string.Join(", ", skipped)}");
}

static string Cell(string text) => text[..Math.Min(text.Length, 200)].Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");

static bool Applies(Action<JsonNode> change, JsonNode document)
{
    try
    {
        JsonNode copy = document.DeepClone();
        change(copy);
        return !JsonNode.DeepEquals(copy, document);
    }
    catch (InvalidOperationException)
    {
        return false;
    }
}

static JsonNode Composition(JsonNode document) => Entry(document, "Composition")["resource"]!;
static JsonArray Sections(JsonNode document) => Composition(document)["section"]!.AsArray();
static JsonNode Section(JsonNode document, string loinc) => Sections(document).First(section => (string?)section?["code"]?["coding"]?[0]?["code"] == loinc)!;
static JsonNode Entry(JsonNode document, string type) => document["entry"]!.AsArray().First(entry => (string?)entry?["resource"]?["resourceType"] == type)!;

static void Remove(JsonNode node, string property)
{
    if (!node.AsObject().Remove(property))
    {
        throw new InvalidOperationException($"there is no {property} to remove");
    }
}

static (string Name, List<(string Name, JsonNode Document)> Examples) ReadPackage(string path)
{
    string name = "unknown package";
    List<(string Name, JsonNode Document)> examples = [];
    using var tar = new TarReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
    while (tar.GetNextEntry() is { } entry)
    {
        if (entry.DataStream is null)
        {
            continue;
        }

        if (entry.Name == "package/package.json")
        {
            JsonNode manifest = JsonNode.Parse(entry.DataStream)!;
            name = $"{manifest["name"]} {manifest["version"]}";
        }
        else if (entry.Name.StartsWith("package/example/", StringComparison.Ordinal) && entry.Name.EndsWith(".json", StringComparison.Ordinal))
        {
            JsonNode example = JsonNode.Parse(entry.DataStream)!;
            if (example is JsonObject && (string?)example["resourceType"] == "Bundle" && (string?)example["type"] == "document")
            {
                examples.Add((Path.GetFileName(entry.Name), example));
            }
        }
    }

    return (name, examples);
}

internal sealed record Issue(bool IsError, string Code, string Path, string Message)
{
    public string WithoutIndexes => Unindexed(ToString());

    public static string Unindexed(string text) => Regex.Replace(text, @"\[\d+\]", string.Empty);

    public override string ToString() => $"{Code} at {Path}: {Message}";
}
