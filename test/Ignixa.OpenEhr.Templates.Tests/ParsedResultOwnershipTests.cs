// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Reflection;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// A parsed template is shared across threads, so no collection reachable from it may be mutable by a
/// caller, including by casting an <see cref="IReadOnlyList{T}"/> back to an array or a dictionary.
/// </summary>
public class ParsedResultOwnershipTests
{
    private static readonly Assembly Model = typeof(OperationalTemplate).Assembly;

    private static readonly Lazy<(string Source, string Property, IEnumerable Collection)[]> Reachable = new(() =>
        Sources().SelectMany(s => Collections(s.Template).Select(c => (s.Source, c.Property, c.Collection))).ToArray());

    [Fact]
    public void GivenParsedTemplates_WhenMutatingAnyReachableCollection_ThenItIsRejected()
    {
        var mutable = Reachable.Value
            .Where(r => !RejectsMutation(r.Collection))
            .Select(r => $"{r.Source}: {r.Property} ({r.Collection.GetType().Name})")
            .Distinct()
            .ToArray();

        mutable.ShouldBeEmpty();
    }

    [Fact]
    public void GivenParsedTemplates_WhenWalked_ThenEveryModelCollectionPropertyIsExercisedNonEmpty()
    {
        var declared = Model.GetExportedTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() is var g &&
                (g == typeof(IReadOnlyList<>) || g == typeof(IReadOnlyDictionary<,>)))
            .Select(Label)
            .ToHashSet(StringComparer.Ordinal);
        var exercised = Reachable.Value.Where(r => Count(r.Collection) > 0).Select(r => r.Property).ToHashSet(StringComparer.Ordinal);

        declared.ShouldNotBeEmpty();
        declared.Except(exercised).Order(StringComparer.Ordinal).ShouldBeEmpty();
    }

    private static IEnumerable<(string Source, OperationalTemplate Template)> Sources()
    {
        foreach (var name in Fixtures.Valid)
        {
            yield return (name, Fixtures.Parse(name));
        }

        yield return ("TestData/lab_report.opt", Fixtures.ParseFile(Fixtures.TestDataPath("lab_report.opt")));
        yield return ("PrimitiveRestrictionTests", PrimitiveRestrictionTests.Restrictions);
        yield return ("synthetic ontologies and assertion variables", Fixtures.ParseXml(SyntheticOpt.Template(
            definitionContent: SyntheticOpt.Attribute(
                "content",
                $"<children xsi:type=\"ARCHETYPE_SLOT\"><rm_type_name>SECTION</rm_type_name>{SyntheticOpt.Occurrences("0", "1")}<node_id>at0001</node_id>" +
                "<includes><expression xsi:type=\"EXPR_LEAF\"><type>C_STRING</type><item xsi:type=\"C_STRING\"><pattern>x</pattern></item>" +
                "<reference_type>constraint</reference_type></expression><variables><name>v</name><definition>d</definition></variables></includes></children>"),
            afterDefinition:
                $"<ontology archetype_id=\"{SyntheticOpt.RootArchetypeId}\">{Terms("en")}</ontology>" +
                $"<component_ontologies archetype_id=\"{SyntheticOpt.RootArchetypeId}\">{Terms("de")}</component_ontologies>")));

        yield return ("synthetic parser warning", Fixtures.ParseXml(SyntheticOpt.Template(definitionContent: SyntheticOpt.StrayElement("at0009"))));

        static string Terms(string language) =>
            $"<term_definitions language=\"{language}\"><items code=\"at0000\"><items id=\"text\">T</items></items></term_definitions>";
    }

    // Every collection reachable from the template through public properties, labelled by the declaring
    // property; dictionary values that are themselves collections are labelled "<property>[]".
    private static IEnumerable<(string Property, IEnumerable Collection)> Collections(OperationalTemplate template)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(template);
        while (pending.TryPop(out var node))
        {
            if (!seen.Add(node))
            {
                continue;
            }

            foreach (var property in node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0 || property.GetValue(node) is not { } value || value is string)
                {
                    continue;
                }

                if (value is IEnumerable collection)
                {
                    foreach (var entry in Expand(Label(property), collection, pending))
                    {
                        yield return entry;
                    }
                }
                else if (value.GetType().Assembly == Model)
                {
                    pending.Push(value);
                }
            }
        }
    }

    private static IEnumerable<(string Property, IEnumerable Collection)> Expand(string label, IEnumerable collection, Stack<object> pending)
    {
        yield return (label, collection);
        var items = collection is IDictionary dictionary ? dictionary.Values : collection;
        foreach (var item in items)
        {
            if (item is IEnumerable nested and not string)
            {
                foreach (var entry in Expand(label + "[]", nested, pending))
                {
                    yield return entry;
                }
            }
            else if (item?.GetType().Assembly == Model)
            {
                pending.Push(item);
            }
        }
    }

    // A non-empty collection must refuse an in-place overwrite through the widest interface it exposes;
    // an empty one must be fixed-size or read-only so nothing can be added.
    private static bool RejectsMutation(IEnumerable collection)
    {
        try
        {
            switch (collection)
            {
                case IDictionary dictionary when dictionary.Count > 0:
                    var key = dictionary.Keys.Cast<object>().First();
                    dictionary[key] = dictionary[key];
                    return false;
                case IDictionary dictionary:
                    return dictionary.IsReadOnly || dictionary.IsFixedSize;
                case IList list when list.Count > 0:
                    list[0] = list[0];
                    return false;
                case IList list:
                    return list.IsReadOnly || list.IsFixedSize;
                default:
                    return false;
            }
        }
        catch (NotSupportedException)
        {
            return true;
        }
    }

    private static int Count(IEnumerable collection) => collection.Cast<object>().Count();

    private static string Label(PropertyInfo property) => $"{property.DeclaringType!.Name}.{property.Name}";
}
