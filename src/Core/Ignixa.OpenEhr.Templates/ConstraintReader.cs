// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
    /// The deepest constraint object, assertion expression and template default value element accepted,
    /// each counted separately: the definition, an assertion's top expression, a template constraint override
    /// and a <c>default_value</c> are at depth 1. The valid CNF corpus nests objects at most 12 deep and
    /// expressions at most 2; the bound keeps recursion and XML copying far from stack exhaustion.
    /// </summary>
    public const int MaxNestingDepth = 64;

    /// <summary>
    /// The longest RM name (<c>rm_type_name</c>, <c>rm_attribute_name</c>) or identifier accepted, in UTF-16 code units as
    /// written (surrounding whitespace included; an entity or CDATA section counts as the characters it decodes to). The
    /// identifiers are node ids, archetype ids, constraint references, codes, terminology ids, languages, term and
    /// binding keys, the codes and terminologies of template default values, and each segment of an internal
    /// reference's target path; <c>template_id</c> is not one (the Application bounds it in UTF-8 bytes). The valid CNF
    /// corpus's longest name is 25 (<c>DV_INTERVAL&lt;DV_DATE_TIME&gt;</c>) and longest identifier 66 (an archetype id);
    /// the bound is a local resource policy, not a standards rule, and keeps every later lookup, comparison or hash of
    /// one a small constant cost.
    /// </summary>
    public const int MaxIdentifierLength = 256;

    private static readonly OptShape ObjectShape = new(["rm_type_name", "occurrences", "node_id"]);

    // ITS-XML T_COMPLEX_OBJECT under the template's constraints: a C_COMPLEX_OBJECT plus an optional default_value.
    // The CNF corpus writes the legacy form, a default_value with none of the object fields, which requires it.
    private static readonly OptShape TemplateObjectShape = ObjectShape.With(["default_value"], repeated: ["attributes"]);

    private static readonly string[] TemplateObjectFields = ["rm_type_name", "occurrences", "node_id", "attributes"];

    // children directly inside a C_COMPLEX_OBJECT, with no C_ATTRIBUTE naming the RM attribute they
    // constrain, are not addressable by path: they are dropped and reported as a warning issue, unless
    // ReadAttributes can attach them (an ITEM_SINGLE's one ELEMENT).
    private static readonly OptShape ComplexShape = ObjectShape.With([], repeated: ["attributes", "children"]);

    private static readonly Interval<int> MandatoryExistence = new(1, true, 1, true);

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
    public static CArchetypeRoot ReadDefinition(TemplateXmlElement definition, List<OperationalTemplateIssue> issues)
    {
        if (XsiType.Find(definition) is not null && XsiType.Resolve(definition) != "C_ARCHETYPE_ROOT")
        {
            throw OptElement.Error(definition, "'definition' must be a C_ARCHETYPE_ROOT");
        }

        return ReadArchetypeRoot(new OptElement(definition, RootShape), issues, depth: 1);
    }

    /// <summary>Reads a <c>CODE_PHRASE</c>.</summary>
    public static CodePhrase ReadCodePhrase(TemplateXmlElement element)
    {
        var phrase = new OptElement(element, CodePhraseShape);
        return new CodePhrase(
            ReadObjectId(phrase.Required("terminology_id"), "terminology_id"),
            ReadIdentifier(phrase.Required("code_string"), "code_string").Trim());
    }

    /// <summary>
    /// Reads a non-empty template identifier without normalizing it. It is not bounded by
    /// <see cref="MaxIdentifierLength"/>: the Application limits it in UTF-8 bytes, with its own error.
    /// </summary>
    public static string ReadTemplateId(TemplateXmlElement element) => ReadObjectId(element, field: null, requireUnpadded: true);

    /// <summary>
    /// Returns the required attribute <paramref name="name"/> of <paramref name="element"/>, refusing a value longer than
    /// <see cref="MaxIdentifierLength"/> (as decoded, before any copy, lookup or hash) at the attribute.
    /// </summary>
    public static string RequiredIdentifierAttribute(TemplateXmlElement element, string name)
    {
        var value = OptElement.RequiredAttribute(element, name);
        CheckLength(element, element.FindAttribute(string.Empty, name)!, name, value.Length);
        return value;
    }

    /// <summary>Reads an <c>ARCHETYPE_TERM</c>: an at-code with its <c>text</c>, <c>description</c> and other items.</summary>
    public static ArchetypeTerm ReadTerm(TemplateXmlElement element)
    {
        var term = new OptElement(element, TermShape);
        var code = RequiredIdentifierAttribute(element, "code");
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in term.Many("items"))
        {
            var id = RequiredIdentifierAttribute(item, "id");
            if (!items.TryAdd(id, OptElement.Text(item)))
            {
                throw OptElement.Error(item, $"duplicate item '{id}' in term '{code}'");
            }
        }

        return new ArchetypeTerm(code, items.ToReadOnlyDictionary());
    }

    /// <summary>Reads the <c>ARCHETYPE_TERM</c>s of one element into a dictionary keyed by at-code.</summary>
    public static IReadOnlyDictionary<string, ArchetypeTerm> ReadTerms(IEnumerable<TemplateXmlElement> elements)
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

        return terms.ToReadOnlyDictionary();
    }

    /// <summary>
    /// Reads a template constraint override (<c>T_COMPLEX_OBJECT</c>) under the template's <c>constraints</c>
    /// and returns its <c>default_value</c>, or <see langword="null"/> when it has none. Its object fields and
    /// attributes are read like any constraint, so syntax errors throw, but nothing is applied to the
    /// definition: each attribute, and an override with neither attributes nor a default, is reported as an
    /// <see cref="OperationalTemplateIssue.UnappliedTemplateConstraintCode"/> warning.
    /// </summary>
    public static TemplateXmlElement? ReadTemplateObject(TemplateXmlElement element, string rmAttributeName, string differentialPath, List<OperationalTemplateIssue> issues)
    {
        // Template.xsd declares T_ATTRIBUTE children as T_COMPLEX_OBJECT and derives no type from it, so an explicit
        // xsi:type may only name T_COMPLEX_OBJECT itself; its base C_COMPLEX_OBJECT is not a valid substitute.
        if (XsiType.Find(element) is not null && XsiType.Resolve(element) is var type && type != "T_COMPLEX_OBJECT")
        {
            throw OptElement.Error(element, $"'{OptElement.Name(element)}' of a template constraint must be a T_COMPLEX_OBJECT, not '{type}'");
        }

        var templateObject = new OptElement(element, TemplateObjectShape);
        if (!Array.Exists(TemplateObjectFields, name => templateObject.Optional(name) is not null))
        {
            return CheckDefaultValue(templateObject.Required("default_value"));
        }

        var (rmTypeName, nodeId, _) = ReadObjectHeader(templateObject);
        var attributes = templateObject.Many("attributes");
        var value = templateObject.Optional("default_value");
        if (attributes.Count == 0 && value is null)
        {
            ParserDiagnostics.Warn(issues, element, OperationalTemplateIssue.UnappliedTemplateConstraintCode, nodeId,
                $"template constraint {Owner()} has no attributes or default value and is not applied");
        }

        foreach (var attributeElement in attributes)
        {
            var attribute = ReadAttribute(attributeElement, issues, depth: 1);
            ParserDiagnostics.Warn(issues, attributeElement, OperationalTemplateIssue.UnappliedTemplateConstraintCode, nodeId,
                $"template constraint on '{attribute.RmAttributeName}' of {Owner()} is not applied to the definition");
        }

        return value is null ? null : CheckDefaultValue(value);

        DiagnosticText Owner() =>
            $"{rmTypeName} {nodeId ?? "without node id"} (T_ATTRIBUTE '{rmAttributeName}' at '{differentialPath}')";
    }

    // template_id (field null) keeps the Application's UTF-8 byte limit and its error; every other object id is an
    // identifier bounded at MaxIdentifierLength before its text is read.
    private static string ReadObjectId(TemplateXmlElement element, string? field, bool requireUnpadded = false)
    {
        var value = new OptElement(element, ObjectIdShape).Required("value");
        var text = field is null ? OptElement.Text(value) : ReadIdentifier(value, field);
        var trimmed = text.AsSpan().Trim();
        if (trimmed.IsEmpty)
        {
            throw OptElement.Error(value, $"'{OptElement.Name(element)}' value must not be empty");
        }

        if (trimmed.Length == text.Length)
        {
            return text;
        }

        if (requireUnpadded)
        {
            throw OptElement.Error(value, "'template_id' value must not have surrounding whitespace");
        }

        return trimmed.ToString();
    }

    private static CObject ReadObject(TemplateXmlElement element, List<OperationalTemplateIssue> issues, int depth)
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
        var nodeId = ReadIdentifier(element.Required("node_id"), "node_id").Trim();
        return (
            ReadName(element, "rm_type_name"),
            nodeId.Length == 0 ? null : ShareName(element.Element, nodeId),
            PrimitiveReader.ReadInterval(element.Required("occurrences"), OptElement.ToInt32));
    }

    /// <summary>
    /// Reads the RM type or attribute name in <paramref name="field"/>, refusing one longer than
    /// <see cref="MaxIdentifierLength"/> as written before it is trimmed, copied or hashed (<see cref="ReadIdentifier"/>).
    /// </summary>
    internal static string ReadName(OptElement element, string field) =>
        ShareName(element.Element, ReadIdentifier(element.Required(field), field).Trim());

    /// <summary>
    /// Returns the text of the leaf element <paramref name="element"/>, refusing it, as <paramref name="field"/>, when it is
    /// longer than <see cref="MaxIdentifierLength"/> as written (<see cref="CheckTextLength"/>); nested elements are
    /// refused as by <see cref="OptElement.Text"/>.
    /// </summary>
    internal static string ReadIdentifier(TemplateXmlElement element, string field)
    {
        CheckTextLength(element, field);
        return OptElement.Text(element);
    }

    /// <summary>
    /// Resolves the <c>xsi:type</c> of a template <c>default_value</c>, the RM type name of the value, refusing one longer
    /// than <see cref="MaxIdentifierLength"/> as written, at the attribute, before it is trimmed, split or resolved.
    /// </summary>
    internal static string ReadDefaultValueType(TemplateXmlElement value)
    {
        if (XsiType.FindAttribute(value) is { } type)
        {
            CheckLength(value, type, "xsi:type", type.Value.Length);
        }

        return XsiType.Resolve(value);
    }

    // The length is summed from the element's direct text nodes (CDATA sections included), as TemplateXmlElement.Value would
    // concatenate (and so copy) them, stopping at the first one past the bound: nothing of the text is copied, trimmed,
    // looked up or hashed before it is admitted.
    private static void CheckTextLength(TemplateXmlElement element, string field)
    {
        var length = 0L;
        foreach (var node in element.Children)
        {
            if (node is TemplateXmlText text && (length += text.Value.Length) > MaxIdentifierLength)
            {
                CheckLength(element, field, length);
            }
        }
    }

    // Splits the target path as OperationalTemplate.Segments does (at a '/' outside brackets) while reading the element's
    // direct text nodes, so nothing is concatenated: each run of characters outside the brackets (the attribute name, and
    // any padding or stray text around it) and each bracketed predicate is counted, padding included, and refused at the
    // first character past the bound. Bracket nesting below the predicate counts towards it.
    private static void CheckTargetPathParts(TemplateXmlElement element)
    {
        var part = 0L;
        var depth = 0;
        foreach (var node in element.Children)
        {
            if (node is not TemplateXmlText text)
            {
                continue;
            }

            foreach (var character in text.Value)
            {
                var boundary = character switch
                {
                    '/' => depth == 0,
                    '[' => depth++ == 0,
                    ']' => --depth == 0,
                    _ => false,
                };
                if (boundary)
                {
                    part = 0;
                }
                else
                {
                    CheckLength(element, "target_path segment", ++part);
                }
            }
        }
    }

    // The reason is fixed text: it never quotes the value, which may be arbitrarily long.
    private static void CheckLength(TemplateXmlElement at, string field, long length)
    {
        if (length > MaxIdentifierLength)
        {
            throw OptElement.Error(at, LengthReason(field));
        }
    }

    private static void CheckLength(TemplateXmlElement owner, TemplateXmlAttribute at, string field, long length)
    {
        if (length > MaxIdentifierLength)
        {
            throw ParserDiagnostics.Error(owner, at.Line, at.Position, LengthReason(field));
        }
    }

    private static DiagnosticText LengthReason(string field) => $"'{field}' exceeds the maximum length of {MaxIdentifierLength} characters";

    private static string ShareName(TemplateXmlElement element, string name)
    {
        var names = ParseScope.Of(element).Names;
        if (names.TryGetValue(name, out var shared))
        {
            return shared;
        }

        names.Add(name, name);
        return name;
    }

    private static void CheckDepth(TemplateXmlElement element, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw OptElement.Error(element, $"'{OptElement.Name(element)}' exceeds the maximum nesting depth of {MaxNestingDepth}");
        }
    }

    // Iterative, so arbitrarily deep data is rejected before the parser copies and serializes it. Children are
    // pushed in reverse so the first element past the bound in document order is the one reported. The identifier leaves
    // a default keeps for later reads, every CODE_PHRASE's code_string and TERMINOLOGY_ID's value (a coded text's
    // defining_code, an ordinal's symbol, a language), are bounded like the definition's; its other text is not.
    private static TemplateXmlElement CheckDefaultValue(TemplateXmlElement value)
    {
        var pending = new Stack<(TemplateXmlElement Element, int Depth, string? ParentName)>();
        pending.Push((value, 1, null));
        while (pending.TryPop(out var next))
        {
            CheckDepth(next.Element, next.Depth);
            if (next.Element.LocalName == "code_string")
            {
                CheckTextLength(next.Element, "code_string");
            }
            else if (next.Element.LocalName == "value" && next.ParentName == "terminology_id")
            {
                CheckTextLength(next.Element, "terminology_id");
            }

            foreach (var child in next.Element.Elements().Reverse())
            {
                pending.Push((child, next.Depth + 1, next.Element.LocalName));
            }
        }

        return value;
    }

    // Children outside any C_ATTRIBUTE come first, as their warnings precede those of the attributes.
    private static IReadOnlyList<CAttribute> ReadAttributes(
        OptElement element, string rmTypeName, string? nodeId, List<OperationalTemplateIssue> issues, int depth)
    {
        var singleItem = ReadStrayChildren(element, rmTypeName, nodeId, issues, depth);
        var attributes = element.Many("attributes").Select(attribute => ReadAttribute(attribute, issues, depth));
        return (singleItem is null ? attributes : attributes.Append(singleItem)).ToReadOnlyList();
    }

    // Reads every child outside a C_ATTRIBUTE in full, so malformed content is still a syntax error rather than hidden.
    // The one such child whose attribute is certain is returned under it; every other is dropped with a warning.
    private static CAttribute? ReadStrayChildren(
        OptElement element, string rmTypeName, string? ownerNodeId, List<OperationalTemplateIssue> issues, int depth)
    {
        var children = element.Many("children");
        foreach (var child in children)
        {
            var stray = ReadObject(child, issues, depth + 1);
            if (children.Count == 1 && IsSingleItem(element, rmTypeName, stray))
            {
                return new CAttribute(ShareName(child, "item"), MandatoryExistence, cardinality: null, matchNegated: null, [stray]);
            }

            ParserDiagnostics.Warn(issues, child, UnaddressableChildrenCode, stray.NodeId,
                $"'children' ({stray.RmTypeName} {stray.NodeId ?? "without node id"}) outside any C_ATTRIBUTE in object {ownerNodeId ?? "without node id"} is not addressable by path and was dropped");
        }

        return null;
    }

    // ITEM_SINGLE has exactly one attribute that can hold an ELEMENT, the mandatory item, so its lone ELEMENT can
    // constrain nothing else. No other type or shape is inferred: a second child, or an object that already
    // constrains attributes, leaves the author's intent open.
    private static bool IsSingleItem(OptElement owner, string ownerRmTypeName, CObject child) =>
        ownerRmTypeName == "ITEM_SINGLE" && child.RmTypeName == "ELEMENT" && owner.Many("attributes").Count == 0;

    private static CComplexObject ReadComplexObject(OptElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CComplexObject(rmTypeName, nodeId, occurrences, ReadAttributes(element, rmTypeName, nodeId, issues, depth));
    }

    private static CArchetypeRoot ReadArchetypeRoot(OptElement element, List<OperationalTemplateIssue> issues, int depth)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CArchetypeRoot(
            rmTypeName,
            nodeId,
            occurrences,
            ReadAttributes(element, rmTypeName, nodeId, issues, depth),
            ReadObjectId(element.Required("archetype_id"), "archetype_id"),
            element.Optional("template_id") is { } templateId ? ReadTemplateId(templateId) : null,
            ReadTerms(element.Many("term_definitions")),
            element.Many("term_bindings").SelectMany(ReadTermBindings).ToReadOnlyList());
    }

    private static IEnumerable<TermBinding> ReadTermBindings(TemplateXmlElement element)
    {
        var set = new OptElement(element, TermShape);
        var terminology = RequiredIdentifierAttribute(element, "terminology");
        return set.Many("items")
            .Select(item => new OptElement(item, TermBindingShape))
            .Select(item => new TermBinding(terminology, RequiredIdentifierAttribute(item.Element, "code"), ReadCodePhrase(item.Required("value"))))
            .ToArray();
    }

    private static ArchetypeSlot ReadSlot(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new ArchetypeSlot(
            rmTypeName,
            nodeId,
            occurrences,
            element.Many("includes").Select(ReadAssertion).ToReadOnlyList(),
            element.Many("excludes").Select(ReadAssertion).ToReadOnlyList());
    }

    // Each segment's attribute name and predicate is an identifier, bounded as written (CheckTargetPathParts) before the
    // path is copied, trimmed, split, matched or shared (hashed), whether or not the path is usable. The whole path is
    // not: one whose parts fit keeps the resolver's length limit, syntax check and accounting.
    private static ArchetypeInternalRef ReadInternalRef(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        var targetPathElement = element.Required("target_path");
        CheckTargetPathParts(targetPathElement);
        var targetPath = OptElement.Text(targetPathElement).Trim();
        var prepared = TemplateConstraintResolver.PrepareTargetPath(targetPath);
        var segments = prepared?
            .Select(step => (ShareName(element.Element, step.Name),
                step.Predicate is { } predicate ? ShareName(element.Element, predicate) : null, step.End))
            .ToReadOnlyList();
        return new ArchetypeInternalRef(rmTypeName, nodeId, occurrences, targetPath, segments);
    }

    private static ConstraintRef ReadConstraintRef(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new ConstraintRef(rmTypeName, nodeId, occurrences, ReadIdentifier(element.Required("reference"), "reference").Trim());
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
            element.Optional("terminology_id") is { } terminology ? ReadObjectId(terminology, "terminology_id") : null,
            new IndexedList<string>(element.Many("code_list").Select(ReadListedCode)),
            element.Optional("assumed_value") is { } assumed ? ReadCodePhrase(assumed) : null,
            referenceSet ? element.RequiredText("referenceSetUri").Trim() : null);
    }

    private static string ReadListedCode(TemplateXmlElement element)
    {
        var code = ReadIdentifier(element, "code_list").Trim();
        return code.Length > 0 ? code : throw OptElement.Error(element, "empty code in 'code_list'");
    }

    private static CDvQuantity ReadQuantity(OptElement element)
    {
        var (rmTypeName, nodeId, occurrences) = ReadObjectHeader(element);
        return new CDvQuantity(
            rmTypeName,
            nodeId,
            occurrences,
            element.Optional("property") is { } property ? ReadCodePhrase(property) : null,
            element.Many("list").Select(ReadQuantityItem).ToReadOnlyList(),
            element.Optional("assumed_value") is { } assumed ? ReadQuantityValue(assumed) : null);
    }

    private static CQuantityItem ReadQuantityItem(TemplateXmlElement element)
    {
        var item = new OptElement(element, QuantityItemShape);
        return new CQuantityItem(
            item.RequiredText("units"),
            item.Optional("magnitude") is { } magnitude ? PrimitiveReader.ReadInterval(magnitude, OptElement.ToDouble) : null,
            item.Optional("precision") is { } precision ? PrimitiveReader.ReadInterval(precision, OptElement.ToInt32) : null,
            item.OptionalText("units_system"),
            item.OptionalText("units_display_name"));
    }

    private static QuantityValue ReadQuantityValue(TemplateXmlElement element)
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
            new IndexedList<Ordinal>(element.Many("list").Select(ReadOrdinal), OrdinalRowComparer.Instance),
            element.Optional("assumed_value") is { } assumed ? ReadOrdinal(assumed) : null);
    }

    private static Ordinal ReadOrdinal(TemplateXmlElement element)
    {
        var ordinal = new OptElement(element, OrdinalShape);
        var symbol = new OptElement(ordinal.Required("symbol"), OrdinalSymbolShape);
        var code = symbol.Optional("defining_code") is { } definingCode
            ? ReadCodePhrase(definingCode)
            : new CodePhrase(
                ReadObjectId(symbol.Required("terminology_id"), "terminology_id"),
                ReadIdentifier(symbol.Required("code_string"), "code_string").Trim());
        return new Ordinal(OptElement.ToInt32(ordinal.Required("value")), code);
    }

    private static CAttribute ReadAttribute(TemplateXmlElement element, List<OperationalTemplateIssue> issues, int depth)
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
            ReadName(attribute, "rm_attribute_name"),
            PrimitiveReader.ReadInterval(attribute.Required("existence"), OptElement.ToInt32),
            multiple ? ReadCardinality(attribute.Required("cardinality")) : null,
            attribute.Optional("match_negated") is { } negated ? OptElement.ToBoolean(negated) : null,
            attribute.Many("children").Select(child => ReadObject(child, issues, depth + 1)).ToReadOnlyList());
    }

    private static Cardinality ReadCardinality(TemplateXmlElement element)
    {
        var cardinality = new OptElement(element, CardinalityShape);
        return new Cardinality(
            OptElement.ToBoolean(cardinality.Required("is_ordered")),
            OptElement.ToBoolean(cardinality.Required("is_unique")),
            PrimitiveReader.ReadInterval(cardinality.Required("interval"), OptElement.ToInt32));
    }

    private static Assertion ReadAssertion(TemplateXmlElement element)
    {
        var assertion = new OptElement(element, AssertionShape);
        return new Assertion(
            assertion.OptionalText("tag"),
            assertion.OptionalText("string_expression"),
            ReadExpression(assertion.Required("expression"), depth: 1),
            assertion.Many("variables")
                .Select(variable => new OptElement(variable, VariableShape))
                .Select(variable => new AssertionVariable(variable.RequiredText("name"), variable.RequiredText("definition")))
                .ToReadOnlyList());
    }

    private static ExprItem ReadExpression(TemplateXmlElement element, int depth)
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
