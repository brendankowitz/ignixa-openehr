// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>Finds the smallest <see cref="TemplateValidationOptions.MaxWorkUnits"/> that lets a validation finish.</summary>
internal static class WorkProbe
{
    public const string WorkLimitMessage = "The template validation work budget was exceeded.";

    /// <summary>A work sink for direct constraint checks that are not under a budget.</summary>
    public static readonly Action<long> NoWork = _ => { };

    public static int SmallestSufficientBudget(Ignixa.OpenEhr.Rm.Composition composition, OperationalTemplate template)
    {
        var low = 1;
        var high = new TemplateValidationOptions().MaxWorkUnits;
        TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = high })
            .ShouldNotContain(issue => issue.Message == WorkLimitMessage);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var exhausted = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = middle })
                .Any(issue => issue.Message == WorkLimitMessage);
            if (exhausted)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>The template with every primitive and specialized list replaced by a list the caller supplies.</summary>
    public static OperationalTemplate WithSuppliedLists(OperationalTemplate template) =>
        new(
            template.TemplateId,
            template.Concept,
            template.Language,
            (CArchetypeRoot)Supply(template.Definition),
            template.Ontology,
            template.ComponentOntologies,
            template.Issues,
            template.DefaultValues);

    private static CObject Supply(CObject node) =>
        node switch
        {
            CArchetypeRoot root => new CArchetypeRoot(
                root.RmTypeName, root.NodeId, root.Occurrences, Supply(root.Children), root.ArchetypeId, root.TemplateId,
                root.TermDefinitions, root.TermBindings),
            CPrimitiveObject primitive => new CPrimitiveObject(
                primitive.RmTypeName, primitive.NodeId, primitive.Occurrences, Supply(primitive.Item)),
            CCodePhrase codes => new CCodePhrase(
                codes.RmTypeName, codes.NodeId, codes.Occurrences, codes.TerminologyId, new List<string>(codes.CodeList),
                codes.AssumedValue, codes.ReferenceSetUri),
            CDvOrdinal ordinal => new CDvOrdinal(
                ordinal.RmTypeName, ordinal.NodeId, ordinal.Occurrences, new List<Ordinal>(ordinal.List), ordinal.AssumedValue),
            CDvQuantity quantity => new CDvQuantity(
                quantity.RmTypeName, quantity.NodeId, quantity.Occurrences, quantity.Property,
                new List<CQuantityItem>(quantity.List), quantity.AssumedValue),
            CComplexObject complex when complex.GetType() == typeof(CComplexObject) => new CComplexObject(
                complex.RmTypeName, complex.NodeId, complex.Occurrences, Supply(complex.Children)),
            _ => node,
        };

    private static List<CAttribute> Supply(IReadOnlyList<CAttribute> attributes) =>
        [.. attributes.Select(attribute => new CAttribute(
            attribute.RmAttributeName,
            attribute.Existence,
            attribute.Cardinality,
            attribute.MatchNegated,
            [.. attribute.Children.Select(Supply)]))];

    private static CPrimitive Supply(CPrimitive item) =>
        item switch
        {
            CString text => text with { List = new List<string>(text.List) },
            CInteger integer => integer with { List = new List<int>(integer.List) },
            CReal real => real with { List = new List<double>(real.List) },
            _ => item,
        };
}
