// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Xml;
using System.Xml.Linq;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// Reads the constraint tree: <c>C_OBJECT</c> subtypes dispatched on <c>xsi:type</c>,
/// <c>C_ATTRIBUTE</c>s, the openEHR archetype profile domain types and slot assertions.
/// </summary>
internal static class ConstraintReader
{
    /// <summary>The <see cref="OperationalTemplateIssue.Code"/> of a dropped, unaddressable <c>children</c> element.</summary>
    public const string UnaddressableChildrenCode = "unaddressable-children";

    /// <summary>
    /// The deepest constraint object and the deepest assertion expression accepted, counted separately:
    /// the definition and an assertion's top expression are at depth 1. The valid CNF corpus nests objects
    /// at most 12 deep and expressions at most 2; the bound keeps recursion far from stack exhaustion.
    /// </summary>
    public const int MaxNestingDepth = 64;

    private static readonly OptShape ObjectShape = new(["rm_type_name", "occurrences", "node_id"]);

    // children directly inside a C_COMPLEX_OBJECT, with no C_ATTRIBUTE naming the RM attribute they
    // constrain, are not addressable by path: they are dropped and reported as a warning issue. The CNF
    // valid corpus contains one (clinical_content_validation.opt).
    private static readonly OptShape ComplexShape = ObjectShape.With([], repeated: ["attributes", "children"]);

    private static readonly OptShape RootShape = ComplexShape.With(
        ["archetype_id", "template_id"],
        repeated: ["term_definitions", "term_bindings"]);

    private static readonly OptShape SlotShape = ObjectShape.With([], repeated: ["includes", "excludes"]);

    private static readonly OptShape InternalRefShape = ObjectShape.With(["target_path"]);

    private static readonly OptShape ConstraintRefShape = ObjectShape.With(["reference"]);

    private static readonly OptShape PrimitiveObjectShape = ObjectShape.With(["item"]);

    private static readonly OptShape CodePhraseConstraintShape = ObjectShape.With(["assumed_value", "terminology_id"], repeated: ["code_list"]);

    private static readonly OptShape CodeReferenceShape = CodePhraseConstraintShape.With(["referenceSetUri"]);

    private static readonly OptShape QuantityShape = ObjectShape.With(["assumed_value", "property"], repeated: ["list"]);

    private static readonly OptShape OrdinalConstraintShape = ObjectShape.With(["assumed_value"], repeated: ["list"]);

    private static readonly OptShape SingleAttributeShape = new(["match_negated", "rm_attribute_name", "existence"], repeated: ["children"]);

    private static readonly OptShape MultipleAttributeShape = SingleAttributeShape.With(["cardinality"]);

    private static readonly OptShape CardinalityShape = new(["is_ordered", "is_unique", "interval"]);

    private static readonly OptShape TermShape = new([], repeated: ["items"]);

    private static readonly OptShape TermBindingShape = new(["value"]);

    private static readonly OptShape ObjectIdShape = new(["value"]);

    private static readonly OptShape CodePhraseShape = new(["terminology_id", "code_string", "preferred_term"]);

    private static readonly OptShape QuantityItemShape = new(["magnitude", "precision", "units", "units_system", "units_display_name"]);

    private static readonly OptShape QuantityValueShape = new(
        ["magnitude", "units", "precision"],
        skipped: ["normal_range", "other_reference_ranges", "normal_status", "magnitude_status", "accuracy", "accuracy_is_percent", "units_system", "units_display_name"]);

    private static readonly OptShape OrdinalShape = new(["value", "symbol"], skipped: ["normal_range", "other_reference_ranges", "normal_status"]);

    // ORDINAL_SYMBOL is either a DV_CODED_TEXT (only defining_code is meaningful in a constraint) or a bare CODE_PHRASE.
    private static readonly OptShape OrdinalSymbolShape = new(
        ["defining_code", "terminology_id", "code_string"],
        skipped: ["value", "hyperlink", "formatting", "mappings", "language", "encoding", "preferred_term"]);

    private static readonly OptShape AssertionShape = new(["tag", "string_expression", "expression"], repeated: ["variables"]);

    private static readonly OptShape VariableShape = new(["name", "definition"]);

    private static readonly OptShape LeafShape = new(["type", "item", "reference_type"]);

    private static readonly OptShape BinaryShape = new(["type", "operator", "precedence_overridden", "left_operand", "right_operand"]);

    private static readonly OptShape UnaryShape = new(["type", "operator", "precedence_overridden", "operand"]);

    /// <summary>
    /// Reads the template <c>definition</c>, a <c>C_ARCHETYPE_ROOT</c> whose <c>xsi:type</c> may be omitted,
    /// adding non-fatal findings to <paramref name="issues"/>.
    /// </summary>
    public static CArchetypeRoot ReadDefinition(XElement definition, List<OperationalTemplateIssue> issues)
    {
        if (XsiType.Find(definition) is not null && XsiType.Resolve(definition) != "C_ARCHETYPE_ROOT")
        {
            throw OptElement.Error(definition, "'definition' must be a C_ARCHETYPE_ROOT");
        }

        return ReadArchetypeRoot(new OptElement(definition, RootShape), issues, depth: 1);
    }

    /// <summary>Reads a <c>CODE_PHRASE</c>.</summary>
    public static CodePhrase ReadCodePhrase(XElement element)
    {
        var phrase = new OptElement(element, CodePhraseShape);
        return new CodePhrase(ReadObjectId(phrase.Required("terminology_id")), phrase.RequiredText("code_string").Trim());
    }

    /// <summary>Reads the non-empty <c>value</c> of an <c>OBJECT_ID</c> such as a template or archetype id.</summary>
    public static string ReadObjectId(XElement element)
    {
        var id = new OptElement(element, ObjectIdShape);
        var value = id.Required("value");
        var text = OptElement.Text(value).Trim();
        return text.Length > 0
            ? text
            : throw OptElement.Error(value, $"'{OptElement.Name(element)}' value must not be empty");
    }

    /// <summary>Reads an <c>ARCHETYPE_TERM</c>: an at-code with its <c>text</c>, <c>description</c> and other items.</summary>
    public static ArchetypeTerm ReadTerm(XElement element)
    {
        var term = new OptElement(element, TermShape);
        var code = term.RequiredAttribute("code");
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in term.Many("items"))
        {
            var id = OptElement.RequiredAttribute(item, "id");
            if (!items.TryAdd(id, OptElement.Text(item)))
            {
                throw OptElement.Error(item, $"duplicate item '{id}' in term '{code}'");
            }
        }

        return new ArchetypeTerm(code, items);
    }

    /// <summary>Reads the <c>ARCHETYPE_TERM</c>s of one element into a dictionary keyed by at-code.</summary>
    public static Dictionary<string, ArchetypeTerm> ReadTerms(IEnumerable<XElement> elements)
    {
        var terms = new Dictionary<string, ArchetypeTerm>(StringComparer.Ordinal);
        foreach (var element in elements)
        {
            var term = ReadTerm(element);
            if (!terms.TryAdd(term.Code, term))
            {
                throw OptElement.Error(element, $"duplicate term definition '{term.Code}'");
            }
        }

        return terms;
    }

    private static CObject ReadObject(XElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        CheckDepth(element, depth);
        var type = XsiType.Resolve(element);
        return type switch
        {
            "C_COMPLEX_OBJECT" => ReadComplexObject(new OptElement(element, ComplexShape), issues, depth),
            "C_ARCHETYPE_ROOT" => ReadArchetypeRoot(new OptElement(element, RootShape), issues, depth),
            "ARCHETYPE_SLOT" => ReadSlot(new OptElement(element, SlotShape)),
            "ARCHETYPE_INTERNAL_REF" => ReadInternalRef(new OptElement(element, InternalRefShape)),
            "CONSTRAINT_REF" => ReadConstraintRef(new OptElement(element, ConstraintRefShape)),
            "C_PRIMITIVE_OBJECT" => ReadPrimitiveObject(new OptElement(element, PrimitiveObjectShape)),
            "C_CODE_PHRASE" => ReadCodePhraseConstraint(new OptElement(element, CodePhraseConstraintShape), referenceSet: false),
            "C_CODE_REFERENCE" => ReadCodePhraseConstraint(new OptElement(element, CodeReferenceShape), referenceSet: true),
            "C_DV_QUANTITY" => ReadQuantity(new OptElement(element, QuantityShape)),
            "C_DV_ORDINAL" => ReadOrdinalConstraint(new OptElement(element, OrdinalConstraintShape)),
            _ => throw OptElement.Error(element, $"unsupported constraint type '{type}' in '{OptElement.Name(element)}'"),
        };
    }

    private static (string RmTypeName, string? NodeId, Interval<int> Occurrences) ReadObjectHeader(OptElement element)
    {
        var nodeId = element.RequiredText("node_id").Trim();
        return (
            element.RequiredText("rm_type_name").Trim(),
            nodeId.Length == 0 ? null : nodeId,
            PrimitiveReader.ReadInterval(element.Required("occurrences"), OptElement.ToInt32));
    }

    private static void CheckDepth(XElement element, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw OptElement.Error(element, $"'{OptElement.Name(element)}' exceeds the maximum nesting depth of {MaxNestingDepth}");
        }
    }

    private static CAttribute[] ReadAttributes(OptElement element, List<OperationalTemplateIssue> issues, int depth) =>
        element.Many("attributes").Select(attribute => ReadAttribute(attribute, issues, depth)).ToArray();

    // The dropped object is read in full so malformed content is still a syntax error rather than hidden by
    // the drop; only the result is discarded. No RM attribute is inferred for it.
    private static void ReportUnaddressableChildren(OptElement element, string? ownerNodeId, List<OperationalTemplateIssue> issues, int depth)
    {
        foreach (var child in element.Many("children"))
        {
            var dropped = ReadObject(child, issues, depth + 1);
            var info = (IXmlLineInfo)child;
            issues.Add(new OperationalTemplateIssue(
                OperationalTemplateIssueSeverity.Warning,
                UnaddressableChildrenCode,
                $"'children' ({dropped.RmTypeName} {dropped.NodeId ?? "without node id"}) outside any C_ATTRIBUTE in object " +
                    $"{ownerNodeId ?? "without node id"} is not addressable by path and was dropped",
                info.LineNumber,
                info.LinePosition,
                dropped.NodeId));
        }
    }

    private static CComplexObject ReadComplexObject(OptElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        ReportUnaddressableChildren(element, nodeId, issues, depth);
        return new CComplexObject(rmTypeName, nodeId, occurrences, ReadAttributes(element, issues, depth));
    }

    private static CArchetypeRoot ReadArchetypeRoot(OptElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        ReportUnaddressableChildren(element, nodeId, issues, depth);
        return new CArchetypeRoot(
            rmTypeName,
            nodeId,
            occurrences,
            ReadAttributes(element, issues, depth),
            ReadObjectId(element.Required("archetype_id")),
            element.Optional("template_id") is { } templateId ? ReadObjectId(templateId) : null,
            ReadTerms(element.Many("term_definitions")),
            element.Many("term_bindings").SelectMany(ReadTermBindings).ToArray());
    }

    private static IEnumerable<TermBinding> ReadTermBindings(XElement element)
    {
        var set = new OptElement(element, TermShape);
        var terminology = set.RequiredAttribute("terminology");
        return set.Many("items")
            .Select(item => new OptElement(item, TermBindingShape))
            .Select(item => new TermBinding(terminology, item.RequiredAttribute("code"), ReadCodePhrase(item.Required("value"))))
            .ToArray();
    }

    private static ArchetypeSlot ReadSlot(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new ArchetypeSlot(
            rmTypeName,
            nodeId,
            occurrences,
            element.Many("includes").Select(ReadAssertion).ToArray(),
            element.Many("excludes").Select(ReadAssertion).ToArray());
    }

    private static ArchetypeInternalRef ReadInternalRef(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new ArchetypeInternalRef(rmTypeName, nodeId, occurrences, element.RequiredText("target_path").Trim());
    }

    private static ConstraintRef ReadConstraintRef(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new ConstraintRef(rmTypeName, nodeId, occurrences, element.RequiredText("reference").Trim());
    }

    private static CPrimitiveObject ReadPrimitiveObject(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        var item = element.Required("item");
        return new CPrimitiveObject(rmTypeName, nodeId, occurrences, PrimitiveReader.Read(item, XsiType.Resolve(item)));
    }

    private static CCodePhrase ReadCodePhraseConstraint(OptElement element, bool referenceSet)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CCodePhrase(
            rmTypeName,
            nodeId,
            occurrences,
            element.Optional("terminology_id") is { } terminology ? ReadObjectId(terminology) : null,
            element.Many("code_list").Select(code => OptElement.Text(code).Trim()).ToArray(),
            element.Optional("assumed_value") is { } assumed ? ReadCodePhrase(assumed) : null,
            referenceSet ? element.RequiredText("referenceSetUri").Trim() : null);
    }

    private static CDvQuantity ReadQuantity(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CDvQuantity(
            rmTypeName,
            nodeId,
            occurrences,
            element.Optional("property") is { } property ? ReadCodePhrase(property) : null,
            element.Many("list").Select(ReadQuantityItem).ToArray(),
            element.Optional("assumed_value") is { } assumed ? ReadQuantityValue(assumed) : null);
    }

    private static CQuantityItem ReadQuantityItem(XElement element)
    {
        var item = new OptElement(element, QuantityItemShape);
        return new CQuantityItem(
            item.RequiredText("units"),
            item.Optional("magnitude") is { } magnitude ? PrimitiveReader.ReadInterval(magnitude, OptElement.ToDouble) : null,
            item.Optional("precision") is { } precision ? PrimitiveReader.ReadInterval(precision, OptElement.ToInt32) : null,
            item.OptionalText("units_system"),
            item.OptionalText("units_display_name"));
    }

    private static QuantityValue ReadQuantityValue(XElement element)
    {
        var value = new OptElement(element, QuantityValueShape);
        return new QuantityValue(
            OptElement.ToDouble(value.Required("magnitude")),
            value.RequiredText("units"),
            value.Optional("precision") is { } precision ? OptElement.ToInt32(precision) : null);
    }

    private static CDvOrdinal ReadOrdinalConstraint(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CDvOrdinal(
            rmTypeName,
            nodeId,
            occurrences,
            element.Many("list").Select(ReadOrdinal).ToArray(),
            element.Optional("assumed_value") is { } assumed ? ReadOrdinal(assumed) : null);
    }

    private static Ordinal ReadOrdinal(XElement element)
    {
        var ordinal = new OptElement(element, OrdinalShape);
        var symbol = new OptElement(ordinal.Required("symbol"), OrdinalSymbolShape);
        var code = symbol.Optional("defining_code") is { } definingCode
            ? ReadCodePhrase(definingCode)
            : new CodePhrase(ReadObjectId(symbol.Required("terminology_id")), symbol.RequiredText("code_string").Trim());
        return new Ordinal(OptElement.ToInt32(ordinal.Required("value")), code);
    }

    private static CAttribute ReadAttribute(XElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        var type = XsiType.Resolve(element);
        var multiple = type switch
        {
            "C_SINGLE_ATTRIBUTE" => false,
            "C_MULTIPLE_ATTRIBUTE" => true,
            _ => throw OptElement.Error(element, $"unsupported attribute type '{type}'"),
        };

        var attribute = new OptElement(element, multiple ? MultipleAttributeShape : SingleAttributeShape);
        return new CAttribute(
            attribute.RequiredText("rm_attribute_name").Trim(),
            PrimitiveReader.ReadInterval(attribute.Required("existence"), OptElement.ToInt32),
            multiple ? ReadCardinality(attribute.Required("cardinality")) : null,
            attribute.Optional("match_negated") is { } negated ? OptElement.ToBoolean(negated) : null,
            attribute.Many("children").Select(child => ReadObject(child, issues, depth + 1)).ToArray());
    }

    private static Cardinality ReadCardinality(XElement element)
    {
        var cardinality = new OptElement(element, CardinalityShape);
        return new Cardinality(
            OptElement.ToBoolean(cardinality.Required("is_ordered")),
            OptElement.ToBoolean(cardinality.Required("is_unique")),
            PrimitiveReader.ReadInterval(cardinality.Required("interval"), OptElement.ToInt32));
    }

    private static Assertion ReadAssertion(XElement element)
    {
        var assertion = new OptElement(element, AssertionShape);
        return new Assertion(
            assertion.OptionalText("tag"),
            assertion.OptionalText("string_expression"),
            ReadExpression(assertion.Required("expression"), depth: 1),
            assertion.Many("variables")
                .Select(variable => new OptElement(variable, VariableShape))
                .Select(variable => new AssertionVariable(variable.RequiredText("name"), variable.RequiredText("definition")))
                .ToArray());
    }

    private static ExprItem ReadExpression(XElement element, int depth)
    {
        CheckDepth(element, depth);
        var type = XsiType.Resolve(element);
        switch (type)
        {
            case "EXPR_LEAF":
                var leaf = new OptElement(element, LeafShape);
                var item = leaf.Required("item");
                var itemType = XsiType.Find(item);
                var primitive = XsiType.TryResolveLeafItem(item) is { } resolved && PrimitiveReader.TypeNames.Contains(resolved)
                    ? PrimitiveReader.Read(item, resolved)
                    : null;
                return new ExprLeaf(
                    leaf.RequiredText("type").Trim(),
                    itemType,
                    primitive is null ? OptElement.Text(item) : null,
                    primitive,
                    leaf.RequiredText("reference_type").Trim());
            case "EXPR_BINARY_OPERATOR":
                var binary = new OptElement(element, BinaryShape);
                return new ExprBinaryOperator(
                    binary.RequiredText("type").Trim(),
                    OptElement.ToInt32(binary.Required("operator")),
                    OptElement.ToBoolean(binary.Required("precedence_overridden")),
                    ReadExpression(binary.Required("left_operand"), depth + 1),
                    ReadExpression(binary.Required("right_operand"), depth + 1));
            case "EXPR_UNARY_OPERATOR":
                var unary = new OptElement(element, UnaryShape);
                return new ExprUnaryOperator(
                    unary.RequiredText("type").Trim(),
                    OptElement.ToInt32(unary.Required("operator")),
                    OptElement.ToBoolean(unary.Required("precedence_overridden")),
                    ReadExpression(unary.Required("operand"), depth + 1));
            default:
                throw OptElement.Error(element, $"unsupported expression type '{type}'");
        }
    }
}
