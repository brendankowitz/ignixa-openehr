// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Compares the static function catalog with the vendored RM 1.1.0 and BASE 1.2.0 BMM.</summary>
public class RmFunctionCatalogTests
{
    private static readonly string[] BmmFiles = ["openehr_base_1.2.0.bmm.json", "openehr_rm_1.1.0.bmm.json"];

    private static readonly string[] BmmSections = ["primitive_types", "class_definitions"];

    [Fact]
    public void GivenTheVendoredBmm_WhenComparedWithTheCatalog_ThenEveryRegisteredTypeHasExactlyItsFunctions()
    {
        var classes = ReadClasses();
        var names = classes.Values.SelectMany(@class => @class.Functions).Concat(RmFunctionCatalog.Names)
            .Distinct(StringComparer.Ordinal).ToList();
        var expectedNames = new HashSet<string>(StringComparer.Ordinal);
        var differences = new List<string>();

        foreach (var type in RmTypeRegistry.All)
        {
            var expected = Functions(type.RmGenericName, classes);
            expectedNames.UnionWith(expected);
            differences.AddRange(names
                .Where(name => RmFunctionCatalog.Contains(type, name) != expected.Contains(name))
                .Select(name => $"{type.RmName}.{name}: BMM {expected.Contains(name)}"));
        }

        differences.ShouldBeEmpty();
        RmFunctionCatalog.Names.Order(StringComparer.Ordinal).ShouldBe(expectedNames.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("DV_PROPORTION", "is_integral", true)]
    [InlineData("DV_QUANTITY", "is_integral", true)]
    [InlineData("DV_COUNT", "is_integral", false)]
    [InlineData("DV_DATE", "year", true)]
    [InlineData("DV_INTERVAL<DV_QUANTITY>", "intersects", true)]
    [InlineData("ITEM_TABLE", "row_count", true)]
    [InlineData("ITEM_TABLE", "rotated", false)]
    [InlineData("COMPOSITION", "path_exists", true)]
    [InlineData("COMPOSITION", "is_equal", true)]
    [InlineData("COMPOSITION", "content", false)]
    public void GivenARegisteredType_WhenAskedForAFunction_ThenInheritedDeclarationsCount(string rmType, string name, bool expected)
    {
        RmTypeRegistry.TryGet(rmType, out var type).ShouldBeTrue();

        RmFunctionCatalog.Contains(type!, name).ShouldBe(expected);
    }

    [Fact]
    public void GivenTheCnfCorpus_WhenItsAttributesAreResolved_ThenOnlyTwoAreNotStored()
    {
        var notStored = Fixtures.Valid.SelectMany(name => TemplateWalker.Walk(Fixtures.Parse(name)))
            .SelectMany(entry => entry.Node.Children, (entry, attribute) => (entry.Node.RmTypeName, attribute.RmAttributeName))
            .Where(pair => RmTypeRegistry.TryGet(pair.RmTypeName, out var type) && type.FindAttribute(pair.RmAttributeName) is null)
            .Distinct().Order().ToList();

        notStored.ShouldBe([("DV_PROPORTION", "is_integral"), ("ITEM_TABLE", "rotated")]);
    }

    private static HashSet<string> Functions(string rmClass, Dictionary<string, BmmClass> classes)
    {
        // Every BMM class conforms to Any, whether or not it lists an ancestor.
        var functions = new HashSet<string>(classes["Any"].Functions, StringComparer.Ordinal);
        var pending = new Stack<string>([rmClass]);
        while (pending.TryPop(out var name))
        {
            functions.UnionWith(classes[name].Functions);
            foreach (var ancestor in classes[name].Ancestors)
            {
                pending.Push(ancestor);
            }
        }

        return functions;
    }

    // AUTHORED_RESOURCE is in both files, so declarations are merged.
    private static Dictionary<string, BmmClass> ReadClasses()
    {
        var classes = new Dictionary<string, BmmClass>(StringComparer.Ordinal);
        foreach (var file in BmmFiles)
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "bmm", file)));
            foreach (var declaration in document.RootElement.EnumerateObject()
                         .Where(section => BmmSections.Contains(section.Name))
                         .SelectMany(section => section.Value.EnumerateObject()))
            {
                if (!classes.TryGetValue(declaration.Name, out var @class))
                {
                    classes.Add(declaration.Name, @class = new BmmClass([], []));
                }

                if (declaration.Value.TryGetProperty("functions", out var functions))
                {
                    @class.Functions.AddRange(functions.EnumerateObject().Select(function => function.Name));
                }

                if (declaration.Value.TryGetProperty("ancestors", out var ancestors))
                {
                    @class.Ancestors.AddRange(ancestors.EnumerateArray().Select(ancestor => ancestor.GetString()!));
                }
            }
        }

        return classes;
    }

    private sealed record BmmClass(List<string> Functions, List<string> Ancestors);
}
