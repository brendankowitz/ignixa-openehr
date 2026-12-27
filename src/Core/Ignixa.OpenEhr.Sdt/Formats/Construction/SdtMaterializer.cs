// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Context;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Formats.Construction;

/// <summary>
/// Builds the typed composition of a staged document once its context is resolved (design section 6): top-down from the
/// staged objects through registered factories and setters, each child created as the storage closure its parent's
/// logical attribute resolves for the staged RM type, lists in staged order (template order, then occurrence index),
/// each value read once by its descriptor, then the context defaults applied to the empty slots the plan names. Every
/// LOCATABLE gets its identity from its route (<see cref="SdtLocatableIdentity"/>); an explicit <c>_name</c> or
/// <c>_archetype_details|raw</c> replaces the derived value only where it keeps the node's identity. A whole fragment is
/// a complete object. The finished graph is checked with <see cref="RmValidator.CheckMandatory"/>. Call-local; refusals
/// are thrown as <see cref="SdtRefusalException"/>, so the caller returns no partial graph.
/// </summary>
internal sealed class SdtMaterializer
{
    private const string NameAttribute = "name";
    private const string ArchetypeDetails = SdtRmAttributes.ArchetypeDetails;
    private const string ValueAttribute = "value";
    private const string EventType = "EVENT";

    private static readonly string[] IntervalFacets = ["width", "math_function"];

    private readonly SdtStagedDocument _document;
    private readonly SdtContextPlan _plan;
    private readonly SdtLedger _ledger;
    private readonly SdtValueScope _scope;
    private readonly WebTemplate _template;
    private readonly OperationalTemplate _source;
    private readonly Dictionary<WebTemplateNode, bool> _discriminated = new(ReferenceEqualityComparer.Instance);
    private readonly SdtFragmentRoutes _routes;
    private readonly IEqualityComparer<string> _attributeNames;

    private SdtMaterializer(SdtStagedDocument document, SdtContextPlan plan, SdtLedger ledger, IEqualityComparer<string> attributeNames)
    {
        _document = document;
        _plan = plan;
        _ledger = ledger;
        _attributeNames = attributeNames;
        _template = document.Template;
        _source = document.Template.Source!;
        _scope = new SdtValueScope(ledger, plan.Language) { References = plan.References, Terminology = plan.Terminology };
        _routes = new SdtFragmentRoutes(new SdtRouteMatch(_template, plan.Language, ledger), _source, ledger);
    }

    /// <summary>
    /// Materializes <paramref name="document"/> with <paramref name="plan"/>, returning the composition and the read's
    /// warnings (the plan's, the descriptors' coalesced by code and location, and unused reference defaults), within
    /// <see cref="SdtFormatOptions.MaxIssues"/> including the slot reserved for <c>diagnostic-limit</c>.
    /// </summary>
    public static (Composition Composition, ImmutableArray<SdtIssue> Warnings) Materialize(SdtStagedDocument document, SdtContextPlan plan, SdtLedger ledger) =>
        Materialize(document, plan, ledger, StringComparer.Ordinal);

    /// <summary>
    /// Materializes as <see cref="Materialize(SdtStagedDocument, SdtContextPlan, SdtLedger)"/> does, grouping each staged
    /// object's children by RM attribute name with <paramref name="attributeNames"/>, which must be ordinal: the tests pass
    /// a counting one to see that each child costs one probe of the grouping index.
    /// </summary>
    internal static (Composition Composition, ImmutableArray<SdtIssue> Warnings) Materialize(
        SdtStagedDocument document, SdtContextPlan plan, SdtLedger ledger, IEqualityComparer<string> attributeNames)
    {
        var materializer = new SdtMaterializer(document, plan, ledger, attributeNames);
        RmTypeInfo type = RmTypeRegistry.Get("COMPOSITION");
        var composition = (Composition)materializer.Structure(
            document.Root, new RmValueTypeResolution(type, type), document.Template.Tree, SdtIssueCodes.RootPath, enclosing: 0);
        materializer.CheckMandatory(composition);
        return (composition, materializer.Warnings());
    }

    private object Build(SdtStagedObject staged, RmAttributeInfo attribute, WebTemplateNode retained, string path, int enclosing)
    {
        // A whole fragment pays for every RM object it decodes, its root included (SdtRawFragment), before decoding.
        if (!IsWholeFragment(staged))
        {
            _ledger.ChargeNode();
        }

        bool structural = staged.Role == SdtStagedObjectRole.Level
            || (staged.Role == SdtStagedObjectRole.Occurrence && staged.Node!.Kind != WebTemplateNodeKind.ElementChoice && SdtRmAttributes.IsStructural(staged.RmType));
        if (!structural)
        {
            return Value(staged, attribute, path, enclosing);
        }

        WebTemplateNode node = staged.Role == SdtStagedObjectRole.Occurrence ? staged.Node! : retained;
        if (IsWholeFragment(staged))
        {
            return Fragment(staged, attribute, retained, path, enclosing);
        }

        return Structure(staged, Resolve(staged, attribute, path), node, path, enclosing);
    }

    /// <summary>Creates a structural object and everything staged below it, then applies its context defaults.</summary>
    private object Structure(SdtStagedObject staged, RmValueTypeResolution type, WebTemplateNode retained, string path, int enclosing)
    {
        object instance = type.Storage.Create();
        Dictionary<(string Attribute, int? Index), List<SdtStagedField>> attributes = staged.FieldsByAttribute(_ledger);
        if (instance is Locatable locatable)
        {
            Identify(staged, attributes, locatable, retained, path, enclosing);
        }

        foreach ((string name, List<SdtStagedObject> children) in ChildrenByAttribute(staged))
        {
            (RmAttributeInfo logical, RmAttributeInfo storage) = Attribute(type, name, path);
            if (storage.IsContainer)
            {
                var list = (IList)storage.CreateContainer();
                for (int position = 0; position < children.Count; position++)
                {
                    list.Add(Build(children[position], logical, retained, Append(path, name, position), enclosing + 2));
                }

                storage.Set(instance, list);
            }
            else
            {
                storage.Set(instance, Build(children[0], logical, retained, Append(path, name, null), enclosing + 1));
            }
        }

        Attributes(staged, attributes, instance, type, path, enclosing);
        foreach (SdtContextDefault value in _plan.DefaultsFor(staged))
        {
            Apply(instance, type.Storage, retained, value, path, enclosing);
        }

        return instance;
    }

    /// <summary>
    /// Reads a value: an element's value or value choice by its template branch, else the value of the parent's
    /// registered attribute at the node's RM type, with the node's template evidence.
    /// </summary>
    private object Value(SdtStagedObject staged, RmAttributeInfo attribute, string path, int enclosing)
    {
        bool elementValue = staged.Role == SdtStagedObjectRole.Value || staged.Node!.Kind == WebTemplateNodeKind.ElementChoice;
        SdtValueSlot? slot = elementValue
            ? SdtValueSlot.ForValueNode(staged.Node!, staged.RmType)
            : SdtValueSlot.Of(attribute, staged.RmType) is { } of
                ? of with { Node = staged.Node, Constraint = staged.Step?.Effective, IsPartySelf = attribute.Name == "composer" && _plan.ComposerSelf }
                : null;
        if (slot is null)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.WrongType, SdtIssueCodes.WrongTypeMessage, MaxOrdinal(staged), path);
        }

        return SdtValueCodec.Read(SdtValueInput.FromStaged(staged, path, enclosing, _ledger), slot, _scope);
    }

    /// <summary>
    /// Reads a whole structural object from its canonical fragment: complete, so it takes no defaults, but it must keep
    /// the identity of the node and of every archetype root inside it and stay on the template's routes
    /// (<see cref="SdtFragmentRoutes"/>), and one of several same-id siblings told apart by name must keep that name.
    /// </summary>
    private object Fragment(SdtStagedObject staged, RmAttributeInfo attribute, WebTemplateNode retained, string path, int enclosing)
    {
        SdtValueSlot slot = SdtValueSlot.Of(attribute, staged.RmType)
            ?? throw SdtRefusals.Refuse(SdtIssueCodes.WrongType, SdtIssueCodes.WrongTypeMessage, MaxOrdinal(staged), path);
        object value = SdtValueCodec.Read(SdtValueInput.FromStaged(staged, path, enclosing, _ledger), slot, _scope);
        if (staged.Role != SdtStagedObjectRole.Occurrence || staged.Step is null)
        {
            // Fields address occurrences only; a collapsed level has no key a fragment could be written at.
            throw SdtRefusals.Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, MaxOrdinal(staged), path);
        }

        WebTemplateNode node = staged.Node!;
        _routes.Check(value, node, staged.Step, SdtRmPathNode.Under(path), reading: true, MaxOrdinal(staged));
        if (value is Locatable locatable && IsDiscriminated(node, retained)
            && locatable.Name?.Value != SdtLocatableIdentity.NodeName(_template, node, _plan.Language, _ledger)?.Value)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, MaxOrdinal(staged), path);
        }

        return value;
    }

    /// <summary>
    /// Gives a LOCATABLE its node id, archetype details and name (design section 6): an explicit <c>_name</c> wins when it
    /// is consistent with a name that tells same-id siblings apart; explicit archetype details must keep the route's
    /// archetype and template identity.
    /// </summary>
    private void Identify(
        SdtStagedObject staged, Dictionary<(string Attribute, int? Index), List<SdtStagedField>> attributes, Locatable locatable, WebTemplateNode retained, string path, int enclosing)
    {
        WebTemplateRouteStep? step = staged.Role == SdtStagedObjectRole.Root ? null : staged.Step;
        locatable.ArchetypeNodeId = SdtLocatableIdentity.NodeId(_source, step);
        Archetyped? details = SdtLocatableIdentity.Details(_source, step);
        if (Has(staged, ArchetypeDetails))
        {
            var explicitDetails = (Archetyped)ReadAttribute(staged, attributes, locatable, ArchetypeDetails, null, path, enclosing);
            CheckDetails(explicitDetails, details, step is null, Append(path, ArchetypeDetails, null), MaxOrdinal(staged, ArchetypeDetails));
            details = explicitDetails;
        }

        locatable.ArchetypeDetails = details;
        DvText? derived = staged.Role switch
        {
            SdtStagedObjectRole.Root => SdtLocatableIdentity.RootName(_source, _plan.Language, _template.DefaultLanguage, _ledger),
            SdtStagedObjectRole.Occurrence => SdtLocatableIdentity.NodeName(_template, staged.Node!, _plan.Language, _ledger),
            _ => SdtLocatableIdentity.LevelName(_source, staged.Step!, _plan.Language, _template.DefaultLanguage, _ledger),
        };
        if (Has(staged, NameAttribute))
        {
            var name = (DvText)ReadAttribute(staged, attributes, locatable, NameAttribute, null, path, enclosing);
            if (staged.Role == SdtStagedObjectRole.Occurrence && IsDiscriminated(staged.Node!, retained) && name.Value != derived?.Value)
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Conflict, SdtIssueCodes.ConflictMessage, MaxOrdinal(staged, NameAttribute), Append(path, NameAttribute, null));
            }

            derived = name;
        }

        locatable.Name = derived ?? throw SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal: null, Append(path, NameAttribute, null));
    }

    /// <summary>Refuses explicit archetype details that do not keep the route's identity (<see cref="SdtLocatableIdentity.KeepsIdentity"/>).</summary>
    private void CheckDetails(Archetyped explicitDetails, Archetyped? derived, bool isRoot, string path, int? ordinal)
    {
        if (!SdtLocatableIdentity.KeepsIdentity(_source, explicitDetails, derived, isRoot))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.TemplateMismatch, SdtIssueCodes.TemplateMismatchMessage, ordinal, path);
        }
    }

    /// <summary>Reads the registered attributes a staged object's fields assign (<c>_uid</c>, <c>_link:i</c>, a history's origin, ...).</summary>
    private void Attributes(
        SdtStagedObject staged, Dictionary<(string Attribute, int? Index), List<SdtStagedField>> attributes, object instance, RmValueTypeResolution type, string path, int enclosing)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (SdtStagedField field in staged.Fields)
        {
            _ledger.ChargeWork(1, field.Ordinal);
            if (field.Address.Attribute is not { } name || name is NameAttribute or ArchetypeDetails)
            {
                continue;
            }

            int count = Math.Max(counts.GetValueOrDefault(name), (field.Address.AttributeIndex ?? 0) + 1);
            if (counts.TryAdd(name, count))
            {
                order.Add(name);
            }

            counts[name] = count;
        }

        foreach (string name in order)
        {
            (_, RmAttributeInfo storage) = Attribute(type, name, path);
            if (name == SdtRmAttributes.SampleCount)
            {
                storage.Set(instance, SampleCount(staged, Append(path, name, null)));
            }
            else if (storage.IsContainer)
            {
                var list = (IList)storage.CreateContainer();
                for (int index = 0; index < counts[name]; index++)
                {
                    list.Add(ReadAttribute(staged, attributes, instance, name, index, path, enclosing));
                }

                storage.Set(instance, list);
            }
            else
            {
                storage.Set(instance, ReadAttribute(staged, attributes, instance, name, null, path, enclosing));
            }
        }
    }

    /// <summary>Reads one registered attribute (one list position) from the fields addressed to it.</summary>
    private object ReadAttribute(
        SdtStagedObject staged, Dictionary<(string Attribute, int? Index), List<SdtStagedField>> attributes, object owner, string name, int? index, string path, int enclosing)
    {
        RmAttributeInfo attribute = RmTypeRegistry.TryGetByClrType(owner.GetType(), out RmTypeInfo? info) ? info.FindAttribute(name)! : throw new UnreachableException("Materialized objects are created from registered RM types.");
        string attributePath = Append(path, name, index);
        SdtValueSlot slot = (name switch
        {
            NameAttribute => SdtValueSlot.Of(attribute, "DV_TEXT") is { } text ? text with { AcceptsCodedText = true } : null,
            SdtRmAttributes.NullFlavour => SdtValueSlot.Of(attribute, "DV_CODED_TEXT") is { } coded ? coded with { Node = SdtNullFlavours.Node } : null,
            _ => SdtValueSlot.Of(attribute, attribute.RmTypeName),
        }) ?? throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, MaxOrdinal(staged, name), attributePath);
        SdtValueInput input = SdtValueInput.FromAttribute(attributes.GetValueOrDefault((name, index)) ?? [], attributePath, enclosing + (attribute.IsContainer ? 2 : 1), _ledger);
        object value = SdtValueCodec.Read(input, slot, _scope);
        if (value is DvCodedText flavour && name == SdtRmAttributes.NullFlavour && !SdtNullFlavours.IsFlavour(flavour))
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, input.Ordinal < 0 ? null : input.Ordinal, attributePath);
        }

        return value;
    }

    /// <summary>Reads an interval event's <c>|sample_count</c>: an integer token within Int32.</summary>
    private static int SampleCount(SdtStagedObject staged, string path)
    {
        SdtStagedField field = staged.Fields.First(field => field.Address.Attribute == SdtRmAttributes.SampleCount);
        return field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out int count)
            ? count
            : throw SdtRefusals.Refuse(SdtIssueCodes.InvalidValue, SdtIssueCodes.InvalidValueMessage, field.Ordinal, path);
    }

    /// <summary>
    /// Applies a context default to its empty slot, creating on the way any single-valued level it passes through: an
    /// event context, an ISM transition, or a required history the template routes through (with its route identity and
    /// the context links every created locatable takes).
    /// </summary>
    private void Apply(object instance, RmTypeInfo type, WebTemplateNode retained, SdtContextDefault value, string path, int enclosing)
    {
        object owner = instance;
        RmTypeInfo ownerType = type;
        string ownerPath = path;
        for (int position = 0; position < value.Path.Length - 1; position++)
        {
            string name = value.Path[position];
            RmAttributeInfo attribute = ownerType.FindAttribute(name)
                ?? throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null, ownerPath);
            ownerPath = Append(ownerPath, name, null);
            enclosing++;
            if (attribute.Get(owner) is not { } next)
            {
                next = Create(attribute, position == 0 ? RouteStep(retained, name) : null, ownerPath, enclosing);
                attribute.Set(owner, next);
            }

            owner = next;
            ownerType = RmTypeRegistry.TryGetByClrType(owner.GetType(), out RmTypeInfo? info) ? info : throw new UnreachableException("Materialized objects are created from registered RM types.");
        }

        string last = value.Path[^1];
        RmAttributeInfo slot = ownerType.FindAttribute(last)
            ?? throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null, ownerPath);
        slot.Set(owner, value.Create(_ledger));
    }

    /// <summary>Creates a level a default passes through, typed and identified by <paramref name="step"/> when the template routes through it.</summary>
    private object Create(RmAttributeInfo attribute, WebTemplateRouteStep? step, string path, int enclosing)
    {
        _ledger.ChargeNode();
        string rmType = step?.RmType ?? attribute.RmTypeName;
        if (!attribute.TryResolveValueType(rmType, out RmValueTypeResolution? resolution) || resolution.Storage.IsAbstract)
        {
            throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null, path);
        }

        object created = resolution.Storage.Create();
        if (created is Locatable locatable)
        {
            locatable.ArchetypeNodeId = step is null ? null : SdtLocatableIdentity.NodeId(_source, step);
            locatable.ArchetypeDetails = step is null ? null : SdtLocatableIdentity.Details(_source, step);
            locatable.Name = (step is null ? null : SdtLocatableIdentity.LevelName(_source, step, _plan.Language, _template.DefaultLanguage, _ledger))
                ?? throw SdtRefusals.Refuse(SdtIssueCodes.MissingRequired, SdtIssueCodes.MissingRequiredMessage, ordinal: null, Append(path, NameAttribute, null));
            foreach (SdtContextDefault links in _plan.CreatedLocatableDefaults)
            {
                Apply(created, resolution.Storage, _template.Tree, links, path, enclosing);
            }
        }

        return created;
    }

    /// <summary>
    /// The registered closure of a structural staged object: the staged RM type through the parent's logical attribute.
    /// An abstract <c>EVENT</c> is a <c>POINT_EVENT</c>, or an <c>INTERVAL_EVENT</c> when it has interval facets (design
    /// section 6); any other abstract type has no unambiguous branch.
    /// </summary>
    private RmValueTypeResolution Resolve(SdtStagedObject staged, RmAttributeInfo attribute, string path)
    {
        string rmType = staged.RmType;
        if (RmTypeRegistry.TryGet(rmType, out RmTypeInfo? info) && info.IsAbstract)
        {
            rmType = info.RmGenericName == EventType
                ? (HasIntervalFacets(staged) ? "INTERVAL_EVENT" : "POINT_EVENT")
                : throw SdtRefusals.Refuse(SdtIssueCodes.WrongType, SdtIssueCodes.WrongTypeMessage, MaxOrdinal(staged), path);
        }

        return attribute.TryResolveValueType(rmType, out RmValueTypeResolution? resolution) && !resolution.Storage.IsAbstract
            ? resolution
            : throw SdtRefusals.Refuse(SdtIssueCodes.WrongType, SdtIssueCodes.WrongTypeMessage, MaxOrdinal(staged), path);
    }

    private static bool HasIntervalFacets(SdtStagedObject staged) =>
        staged.Children.Any(child => IntervalFacets.Contains(child.Step?.Attribute)) || Has(staged, SdtRmAttributes.SampleCount);

    /// <summary>
    /// True when <paramref name="node"/> shares its node id and attribute with another child of <paramref name="parent"/>,
    /// so only its name tells them apart.
    /// </summary>
    private bool IsDiscriminated(WebTemplateNode node, WebTemplateNode parent)
    {
        if (_discriminated.TryGetValue(node, out bool known))
        {
            return known;
        }

        _ledger.ChargeWork(1 + parent.Children.Count);
        WebTemplateRouteStep own = node.Route[SdtRmPath.ObjectStep(node)];
        bool shared = parent.Children.Any(sibling => !ReferenceEquals(sibling, node)
            && sibling.Route.Count == node.Route.Count
            && SdtRmPath.ObjectStep(sibling) is var step and >= 0
            && sibling.Route[step].Attribute == own.Attribute
            && sibling.Route[step].Predicate == own.Predicate);
        _discriminated[node] = shared;
        return shared;
    }

    /// <summary>The route step through <paramref name="attribute"/> from <paramref name="retained"/> that its children's routes start with.</summary>
    private WebTemplateRouteStep? RouteStep(WebTemplateNode retained, string attribute)
    {
        _ledger.ChargeWork(1 + retained.Children.Count);
        return retained.Children.Select(child => child.Route.Count > 0 ? child.Route[0] : null).FirstOrDefault(step => step?.Attribute == attribute);
    }

    private (RmAttributeInfo Logical, RmAttributeInfo Storage) Attribute(RmValueTypeResolution type, string name, string path) =>
        type.Logical.FindAttribute(name) is { } logical && type.Storage.FindAttribute(name) is { } storage
            ? (logical, storage)
            : throw SdtRefusals.Refuse(SdtIssueCodes.UnsupportedTemplate, SdtIssueCodes.UnsupportedTemplateMessage, ordinal: null, path);

    /// <summary>Checks the finished graph's mandatory attributes; the first finding refuses the read at its RM path.</summary>
    private void CheckMandatory(Composition composition)
    {
        _ledger.ChargeWork(_ledger.Nodes);

        // The validator is opaque: polled immediately before it starts and as soon as it returns.
        _ledger.Poll();
        var findings = RmValidator.CheckMandatory(composition);
        _ledger.Poll();
        if (findings is [var first, ..])
        {
            string code = first.Rule == RmValidationRules.Cardinality ? SdtIssueCodes.Cardinality : SdtIssueCodes.MissingRequired;
            string message = code == SdtIssueCodes.Cardinality ? SdtIssueCodes.CardinalityMessage : SdtIssueCodes.MissingRequiredMessage;
            throw SdtRefusals.Refuse(code, message, ordinal: null, first.Path);
        }
    }

    /// <summary>
    /// The read's warnings: the plan's, then the descriptors' coalesced by code and location without list positions, then
    /// unused reference defaults; one more than <see cref="SdtFormatOptions.MaxIssues"/> − 1 refuses with <c>diagnostic-limit</c>.
    /// </summary>
    private ImmutableArray<SdtIssue> Warnings()
    {
        ImmutableArray<SdtIssue>.Builder warnings = ImmutableArray.CreateBuilder<SdtIssue>();
        warnings.AddRange(_plan.Warnings);
        var seen = new HashSet<(string Code, string Path)>();
        foreach (SdtIssue warning in _scope.Warnings)
        {
            _ledger.ChargeWork(1 + SdtLedger.ScanUnits(warning.Path.Length));
            if (seen.Add((warning.Code, WithoutPositions(warning.Path))))
            {
                Add(warnings, warning);
            }
        }

        foreach (SdtIssue warning in _plan.UnusedReferenceWarnings())
        {
            Add(warnings, warning);
        }

        return warnings.ToImmutable();
    }

    private void Add(ImmutableArray<SdtIssue>.Builder warnings, SdtIssue warning)
    {
        if (warnings.Count >= _ledger.Options.MaxIssues - 1)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DiagnosticLimit, ordinal: null);
        }

        warnings.Add(warning);
    }

    private static string WithoutPositions(string path)
    {
        var builder = new StringBuilder(path.Length);
        bool inIndex = false;
        foreach (char character in path)
        {
            inIndex = character == '[' || (inIndex && character != ']');
            if (!inIndex && character != ']')
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Groups the staged children by RM attribute, each group in staged order (template order, then index). An ordinal
    /// index finds a child's group in one probe: the attributes are not checked against the RM until after grouping, so
    /// they can be many and distinct (R40e C008).
    /// </summary>
    private List<(string Name, List<SdtStagedObject> Children)> ChildrenByAttribute(SdtStagedObject staged)
    {
        _ledger.ChargeWork(staged.Children.Length);
        return SdtOrderedGroups.Group(staged.Children, child => child.Step?.Attribute ?? ValueAttribute, _attributeNames);
    }

    private static bool IsWholeFragment(SdtStagedObject staged) => staged.Fields.Any(field => field.Address is { IsRaw: true, Attribute: null, Prefix.Length: 0 });

    private static bool Has(SdtStagedObject staged, string attribute) => staged.Fields.Any(field => field.Address.Attribute == attribute);

    /// <summary>The highest property visit of the fields of <paramref name="staged"/> (of <paramref name="attribute"/> only, when given), or <see langword="null"/>.</summary>
    private static int? MaxOrdinal(SdtStagedObject staged, string? attribute = null)
    {
        int ordinal = -1;
        foreach (SdtStagedField field in staged.Fields)
        {
            if (attribute is null || field.Address.Attribute == attribute)
            {
                ordinal = Math.Max(ordinal, field.Ordinal);
            }
        }

        foreach (SdtStagedObject child in attribute is null ? staged.Children : [])
        {
            ordinal = Math.Max(ordinal, MaxOrdinal(child) ?? -1);
        }

        return ordinal < 0 ? null : ordinal;
    }

    private static string Append(string path, string attribute, int? index)
    {
        var builder = new StringBuilder(path == SdtIssueCodes.RootPath ? string.Empty : path);
        SdtRmPath.Append(builder, attribute, index);
        return builder.ToString();
    }
}
