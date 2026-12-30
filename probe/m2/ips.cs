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
// "Missed" and errors on a published example are findings, not failures. Exit code other than 0: the package holds no
// profile, or no document that every change applies to, or the package could not be read, or a validation threw.

using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json.Nodes;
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

(string Name, Action<JsonNode> Change)[] defects =
[
    ("Base rule: Composition.status missing", d => Remove(Composition(d), "status")),
    ("Profile minimum: Composition.subject missing", d => Remove(Composition(d), "subject")),
    ("Pattern: Composition.type is not 60591-5", d => Composition(d)["type"]!["coding"]![0]!["code"] = "11503-0"),
    ("Slice minimum: no allergies section", d => Sections(d).Remove(Section(d, Allergies))),
    ("Slice minimum: no medications section", d => Sections(d).Remove(Section(d, Medications))),
    ("Slice maximum: two allergies sections", d => Sections(d).Add(Section(d, Allergies).DeepClone())),
    ("Inside a slice: allergies section without title", d => Remove(Section(d, Allergies), "title")),
    ("Inside a slice: allergies entry refers to a Condition", d => Section(d, Allergies)["entry"]![0]!["reference"] = (string)Entry(d, "Condition")["fullUrl"]!),
    ("Bundle slice minimum: no Patient entry", d => d["entry"]!.AsArray().Remove(Entry(d, "Patient"))),
    ("Bundle: type is collection", d => d["type"] = "collection"),
    ("Bundle: no identifier", d => Remove(d, "identifier")),
    ("Entry: AllergyIntolerance without code", d => Remove(Entry(d, "AllergyIntolerance")["resource"]!, "code")),
];

IReadOnlyList<ExtractedResource> resources;
await using (FileStream package = File.OpenRead(args[0]))
{
    resources = (await new PackageExtractor(NullLogger<PackageExtractor>.Instance).ExtractAsync(package, CancellationToken.None)).Resources;
}

int profiles = resources.Count(resource => resource.ResourceType == "StructureDefinition");
(string PackageName, List<(string Name, JsonNode Document)> examples) = ReadPackage(args[0]);
JsonNode? subject = examples.Select(example => example.Document).FirstOrDefault(document => defects.All(defect => Applies(defect.Change, document)));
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
    Console.WriteLine($"| {name} | {Accepted(Errors(document, ValidationDepth.Spec))} | {Accepted(Errors(document, ValidationDepth.Full))} |");
}

JsonNode declared = subject.DeepClone();
DeclareProfiles(declared);
string[] knownPublished = Errors(subject, ValidationDepth.Full);
string[] knownDeclared = Errors(declared, ValidationDepth.Full);
Console.WriteLine($"\nThe same document with IPS profiles declared on its entries, full depth: {Accepted(knownDeclared)}.");
Console.WriteLine("\n| Defect, full depth | As published | Profiles declared on the entries |\n| --- | --- | --- |");
foreach ((string name, Action<JsonNode> change) in defects)
{
    Console.WriteLine($"| {name} | {Caught(subject, change, knownPublished)} | {Caught(declared, change, knownDeclared)} |");
}

return 0;

string[] Errors(JsonNode document, ValidationDepth depth)
{
    IElement element = JsonSourceNodeFactory.Parse(document.ToJsonString()).ToElement(provider);
    var schema = resolver.ResolveForElement(element) ?? throw new InvalidOperationException("no schema for the document");
    return [.. schema.Validate(element, new ValidationSettings { Depth = depth }).Issues
        .Where(issue => issue.Severity is IssueSeverity.Error or IssueSeverity.Fatal)
        .Select(issue => $"{issue.Code} at {issue.Path}: {issue.Message}").Distinct()];
}

string Caught(JsonNode document, Action<JsonNode> change, string[] known)
{
    JsonNode changed = document.DeepClone();
    change(changed);
    return Errors(changed, ValidationDepth.Full).Except(known).FirstOrDefault() is { } error ? "caught: " + Cell(error) : "**missed**";
}

// Only for the types with exactly one profile in the package: for the others (Observation) the right one depends on the content.
void DeclareProfiles(JsonNode document)
{
    Dictionary<string, string> profileOf = resources.Where(resource => resource.ResourceType == "StructureDefinition")
        .Select(resource => JsonNode.Parse(resource.ResourceJson)!)
        .Where(definition => (string?)definition["derivation"] == "constraint")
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

static string Accepted(string[] errors) => errors.Length == 0 ? "accepted" : $"**errors: {errors.Length}**, first: {Cell(errors[0])}";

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
