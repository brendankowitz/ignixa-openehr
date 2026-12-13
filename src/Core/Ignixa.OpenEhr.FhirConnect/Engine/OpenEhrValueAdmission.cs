// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Globalization;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Decides before construction whether the composition builder will take a whole value at a leaf, and with which RM
/// type hint, so a value the builder would refuse is omitted instead of failing the whole build.
/// </summary>
/// <remarks>
/// This mirrors, over the public template and RM APIs, the builder's choice among a leaf's template alternatives (one
/// concrete hint selects exactly one; a fixed concrete alternative is not extensible) and its whole-value shape check
/// (every populated member is admitted by the selected constraint or required by the RM). Paths has no public,
/// non-mutating admission API (see the 11.8 CHANGE request); a difference between the two fails closed, because the
/// plan reports a builder rejection as fatal. Template value domains (units, code lists, ranges) are not checked here:
/// template validation of the built composition is the final gate. Internal references inside a value's constraint
/// are refused rather than followed. With projection it drops, instead of refusing, exactly the members it would refuse
/// only because the constraint does not declare them (see the projection part). Not thread-safe; one instance checks
/// one value.
/// </remarks>
internal sealed partial class OpenEhrValueAdmission
{
    private const int MaxDepth = 128;
    private static readonly (string Code, string Message) NotAdmitted = Constraint("the value has a populated member that the template does not admit at this target");
    private static readonly (string Code, string Message) AssertionChanged =
        Constraint("the template does not declare this member of the value, and dropping it would change what the value asserts, so the value is not mapped");
    private static readonly (string Code, string Message) Exhausted = (FhirConnectIssueCodes.MappingLimit, "the conversion spends more planning work than allowed on openEHR values");

    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, RmTypeInfo> _storageTypes = new(ReferenceEqualityComparer.Instance);
    private readonly Func<long, bool> _charge;
    private readonly List<string>? _dropped;

    private OpenEhrValueAdmission(Func<long, bool> charge, List<string>? dropped = null)
    {
        _charge = charge;
        _dropped = dropped;
    }

    // The member path, relative to the leaf, of a projection's refusal (a member it may not drop); null otherwise.
    private string? RefusedAt { get; set; }

    /// <summary>Checks <paramref name="value"/> for the leaf <paramref name="leaf"/>, projecting it when asked.</summary>
    /// <param name="charge">Reserves work from the plan before visiting alternatives, values, members, list items, text or copies.</param>
    /// <param name="dropped">
    /// Null to check the value as it is. Otherwise the value is projected (DECISION p11-value-projection): each optional
    /// member that the check would refuse only because the constraint does not declare it is dropped instead, and its
    /// path relative to the leaf, built of RM attribute names and 1-based list positions (for example
    /// <c>units_system</c> or <c>mappings[2]/target/preferred_term</c>), is added here. The list is only meaningful when
    /// the check succeeds.
    /// </param>
    /// <param name="hint">The RM type hint the builder needs to choose the leaf's alternative; null when it needs none.</param>
    /// <param name="admitted">
    /// The value to stage: <paramref name="value"/> itself unless a member was dropped, then a copy that shares every
    /// unchanged part (the given objects are never modified).
    /// </param>
    /// <param name="refusedAt">
    /// For a projection refused because it would drop a member that changes what the value asserts (see
    /// <c>ChangesAssertion</c>), that member's path relative to the leaf; otherwise null (the refusal is about the value).
    /// </param>
    /// <returns>
    /// Null when the builder takes the (projected) value; otherwise an issue code and a fixed, value-free message. The
    /// code is <see cref="FhirConnectIssueCodes.MappingLimit"/> when the work or nesting limit prevented the check.
    /// </returns>
    public static (string Code, string Message)? Check(
        OpenEhrTarget leaf, object value, Func<long, bool> charge, List<string>? dropped, out string? hint, out object admitted, out string? refusedAt)
    {
        admitted = value;
        refusedAt = null;
        if (Select(leaf, value, charge, out var choice, out hint) is { } refused)
        {
            return refused;
        }

        if (choice.Type is not { } selected)
        {
            var logical = leaf.LeafAttribute!;
            var storage = leaf.OwnerType!.Storage.FindAttribute(logical.Name)!;
            if (value is string text && !charge(PlanTextWork.AdditionalUnits(text)))
            {
                return Exhausted;
            }

            return logical.ElementClrType != typeof(object) && logical.ElementClrType.IsInstanceOfType(value) && storage.ElementClrType.IsInstanceOfType(value)
                ? null
                : (FhirConnectIssueCodes.TemplateConstraint, "the value is not of the type the target holds");
        }

        var admission = new OpenEhrValueAdmission(charge, dropped);
        if (admission.Shape(value, selected, choice.Node, dropped is null ? null : string.Empty, out admitted) is { } finding)
        {
            refusedAt = admission.RefusedAt;
            return finding;
        }

        return RmValidator.Validate(admitted).Count == 0 ? null : (FhirConnectIssueCodes.TemplateConstraint, "the value breaks an RM rule of its type");
    }

    /// <summary>
    /// Pays for a construction-context value as the tree a consumer sees: siblings can share a value, but each use
    /// costs a full visit. Only a reference on the current ancestry is a cycle.
    /// </summary>
    public static (string Code, string Message)? Measure(object value, Func<long, bool> charge) =>
        new OpenEhrValueAdmission(charge).Visit(value);

    private static (string Code, string Message) Constraint(string message) => (FhirConnectIssueCodes.TemplateConstraint, message);

    // The leaf's template alternative the builder selects for the value, and the RM type hint it needs for that (see Check).
    private static (string Code, string Message)? Select(OpenEhrTarget leaf, object value, Func<long, bool> charge, out Choice choice, out string? hint)
    {
        hint = null;
        choice = null!;

        // Charged before the alternatives are scanned: once to resolve them, and once more to match a hint.
        if (!charge(2L * Math.Max(1, leaf.LeafCandidates.Length)))
        {
            return Exhausted;
        }

        var logical = leaf.LeafAttribute!;
        var storage = leaf.OwnerType!.Storage.FindAttribute(logical.Name)!;
        Choice[] options = leaf.LeafCandidates.IsEmpty
            ? [Option(null, logical.RmTypeName, logical, storage)]
            : [.. leaf.LeafCandidates.Select(candidate => Option(candidate, candidate.RmTypeName, logical, storage))];
        if (options.Any(option => !option.IsUsable))
        {
            return (FhirConnectIssueCodes.TemplateConstraint, "a template type at this target cannot be stored in its RM attribute");
        }

        choice = options[0];
        if (options.Length > 1 || choice.Type?.Logical.IsAbstract == true)
        {
            if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var valueType))
            {
                return (FhirConnectIssueCodes.TemplateConstraint, "the value is not an RM value of a type the template admits at this target");
            }

            var hinted = options.Select(option => WithHint(option, valueType.RmName, logical, storage)).OfType<Choice>().ToArray();
            if (hinted.Length != 1)
            {
                return hinted.Length == 0
                    ? (FhirConnectIssueCodes.TemplateConstraint, "the value's RM type is not one that the template admits at this target")
                    : (FhirConnectIssueCodes.AmbiguousType, "the value's RM type matches several template alternatives at this target");
            }

            choice = hinted[0];
            hint = valueType.RmName;
        }

        return null;
    }

    private (string Code, string Message)? Enter(object value)
    {
        if (!_ancestors.Add(value))
        {
            return Constraint("the openEHR value is cyclic");
        }

        return _ancestors.Count > MaxDepth ? (FhirConnectIssueCodes.MappingLimit, "the openEHR value exceeds the supported nesting depth") : null;
    }

    private (string Code, string Message)? Visit(object? value)
    {
        if (!_charge(1))
        {
            return Exhausted;
        }

        if (value is string text)
        {
            return _charge(PlanTextWork.AdditionalUnits(text)) ? null : Exhausted;
        }

        if (value is null || !RmTypeRegistry.TryGetByClrType(value.GetType(), out var type) || type.IsEnumeration)
        {
            return null;
        }

        if (Enter(value) is { } refused)
        {
            return refused;
        }

        foreach (var attribute in type.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            if (!_charge(1))
            {
                return Exhausted;
            }

            if (member is IList list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (!_charge(1))
                    {
                        return Exhausted;
                    }

                    if (Visit(list[i]) is { } failure)
                    {
                        return failure;
                    }
                }
            }
            else if (member is IDictionary dictionary)
            {
                foreach (DictionaryEntry entry in dictionary)
                {
                    if ((Visit(entry.Key) ?? Visit(entry.Value)) is { } failure)
                    {
                        return failure;
                    }
                }
            }
            else if (Visit(member) is { } failure)
            {
                return failure;
            }
        }

        _ancestors.Remove(value);
        return null;
    }

    // A scalar the builder writes into an RM primitive attribute (mirrors the builder's scalar-slot rule).
    private static bool IsScalarType(RmAttributeInfo attribute, CObject? node, string type) =>
        ((string.Equals(PrimitiveStorageName(type), attribute.RmTypeName, StringComparison.Ordinal)
            || (type, attribute.RmTypeName) is ("INTEGER", "Integer64") or ("REAL", "Double"))
            && !RmTypeRegistry.TryGet(attribute.RmTypeName, out _))
        || (attribute.RmTypeName == "String" && attribute.ElementClrType == typeof(string)
            && (node is CPrimitiveObject { Item: CDate or CDateTime or CTime or CDuration }
                || (node is CComplexObject { Children.Count: 0 }
                    && type.ToUpperInvariant() is "ISO8601_DATE" or "ISO8601_DATE_TIME" or "ISO8601_TIME"
                        or "ISO8601_DURATION" or "ISO8601_TIMEZONE" or "ISO8601_TYPE")));

    private static string PrimitiveStorageName(string name) => name switch
    {
        "REAL" => "Real",
        "DOUBLE" => "Double",
        "INTEGER" => "Integer",
        "INTEGER64" => "Integer64",
        "BOOLEAN" => "Boolean",
        "STRING" or "DATE" or "DATE_TIME" or "TIME" or "DURATION" => "String",
        "CHARACTER" => "Character",
        "OCTET" => "Octet",
        "URI" => "Uri",
        _ => name,
    };

    private static Choice Option(CObject? node, string type, RmAttributeInfo logical, RmAttributeInfo storage) =>
        logical.TryResolveValueType(type, out var logicalValue) && storage.TryResolveValueType(logicalValue.Logical.RmName, out var storageValue)
            ? new Choice(node, new RmValueTypeResolution(logicalValue.Logical, storageValue.Storage), true)
            : new Choice(node, null, IsScalarType(logical, node, type) && storage.ElementClrType == logical.ElementClrType);

    private static Choice? WithHint(Choice choice, string hint, RmAttributeInfo logical, RmAttributeInfo storage)
    {
        if (choice.Type is not { } allowed)
        {
            return null;
        }

        var hinted = Option(choice.Node, hint, logical, storage);
        if (hinted.Type is not { Logical.IsAbstract: false, Logical.IsEnumeration: false } type)
        {
            return null;
        }

        // A fixed concrete alternative is not extensible; an abstract one admits a conforming subtype.
        var constraintName = choice.Node?.RmTypeName ?? allowed.Logical.RmName;
        return (allowed.Logical.IsAbstract ? RmTypeConformance.ConformsTo(type.Logical, constraintName) : type.Logical == allowed.Logical)
            ? hinted
            : null;
    }

    private static List<CAttribute> Declarations(CObject? constraint, string name) =>
        constraint?.Children.Where(declaration => string.Equals(declaration.RmAttributeName, name, StringComparison.Ordinal)).ToList() ?? [];

    private static bool AllowsTerminalWithoutChild(RmTypeInfo owner, RmAttributeInfo attribute, CObject? parent, List<CAttribute> declarations) =>
        !attribute.IsContainer && (declarations.Count == 0
            ? OpenEhrTarget.AllowsUndeclaredTerminal(owner, attribute) || OpenEhrTarget.HasQuantityMember(parent, attribute.Name)
            : declarations.Any(declaration => OpenEhrTarget.Upper(declaration.Existence) > 0 && declaration.Children.Count == 0)
                && !RmTypeRegistry.TryGet(attribute.RmTypeName, out _));

    // With projection (_dropped set), an undeclared optional member is dropped instead of refused and admitted is the
    // value without it; path is then the member path so far (null without projection, so no path is built).
    private (string Code, string Message)? Shape(object value, RmValueTypeResolution selected, CObject? constraint, string? path, out object admitted)
    {
        admitted = value;
        if (!_charge(1))
        {
            return Exhausted;
        }

        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var source) || (source != selected.Logical && source != selected.Storage))
        {
            return Constraint("the value is not of the RM type that the template selects at this target");
        }

        if (selected.Logical.IsEnumeration)
        {
            return null;
        }

        if (Enter(value) is { } failure)
        {
            return failure;
        }

        if (!_storageTypes.TryAdd(value, selected.Storage) && _storageTypes[value] != selected.Storage)
        {
            return Constraint("a part of the value is shared between members of incompatible types");
        }

        Dictionary<RmAttributeInfo, object?>? changed = null;
        foreach (var attribute in source.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            if (!_charge(1))
            {
                return Exhausted;
            }

            if (selected.Logical.FindAttribute(attribute.Name) is not { } logical || selected.Storage.FindAttribute(attribute.Name) is not { } storage)
            {
                return NotAdmitted;
            }

            var declarations = Declarations(constraint, logical.Name);
            var memberPath = path is null ? null : path + logical.Name;
            object? kept;
            if (memberPath is not null && IsUndeclaredOptional(selected.Logical, logical, constraint, declarations))
            {
                if (ChangesAssertion(selected.Logical, logical.Name))
                {
                    RefusedAt = memberPath;
                    return AssertionChanged;
                }

                Drop(memberPath);
                kept = null;
            }
            else if (Attribute(member, selected.Logical, logical, storage, constraint, declarations, memberPath, out var admittedMember) is { } finding)
            {
                return finding;
            }
            else
            {
                kept = admittedMember;
            }

            if (!ReferenceEquals(kept, member))
            {
                (changed ??= []).Add(attribute, kept);
            }
        }

        _ancestors.Remove(value);
        if (changed is not null)
        {
            if (!_charge(source.Attributes.Count))
            {
                return Exhausted;
            }

            admitted = Copy(source, value, changed);
        }

        return null;
    }

    private (string Code, string Message)? Attribute(
        object member, RmTypeInfo owner, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? constraint, List<CAttribute> declarations, string? path, out object admitted)
    {
        admitted = member;
        var candidates = Candidates(declarations);
        if (candidates.Any(candidate => candidate is ArchetypeInternalRef))
        {
            return Constraint("the template constrains a populated member of the value through an internal reference, which is not followed");
        }

        if (candidates.Length > 1)
        {
            return Constraint("a populated member of the value has several template alternatives");
        }

        var candidate = candidates.SingleOrDefault();
        if (candidate is null && !AllowsTerminalWithoutChild(owner, attribute, constraint, declarations))
        {
            return NotAdmitted;
        }

        if (!attribute.IsContainer)
        {
            return Member(member, attribute, storage, candidate, path, out admitted);
        }

        if (attribute.ContainerType is not "List" || member is not IList list || candidate is null)
        {
            return NotAdmitted;
        }

        // The count is checked before any item is visited, projected or copied.
        var capacity = Math.Min(OpenEhrTarget.Upper(candidate.Occurrences), attribute.CardinalityUpper ?? int.MaxValue);
        var templateCapacity = declarations
            .Where(declaration => declaration.Children.Any(child => ReferenceEquals(child, candidate)) && OpenEhrTarget.Upper(declaration.Existence) > 0)
            .Max(declaration => declaration.Cardinality is { } cardinality ? OpenEhrTarget.Upper(cardinality.Interval) : int.MaxValue);
        if (list.Count > Math.Min(capacity, templateCapacity))
        {
            return Constraint("a populated list of the value has more members than the template allows");
        }

        IList? copy = null;
        for (var i = 0; i < list.Count; i++)
        {
            if (!_charge(1))
            {
                return Exhausted;
            }

            if (list[i] is not { } item)
            {
                return Constraint("a list of the value has a null member");
            }

            if (Member(item, attribute, storage, candidate, path is null ? null : string.Create(CultureInfo.InvariantCulture, $"{path}[{i + 1}]"), out var admittedItem) is { } finding)
            {
                return finding;
            }

            if (copy is null && !ReferenceEquals(admittedItem, item))
            {
                // Charged before the earlier items are copied over.
                if (!_charge(i))
                {
                    return Exhausted;
                }

                copy = (IList)attribute.CreateContainer();
                for (var j = 0; j < i; j++)
                {
                    copy.Add(list[j]);
                }
            }

            copy?.Add(admittedItem);
        }

        admitted = copy ?? member;
        return null;
    }

    private (string Code, string Message)? Member(object member, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? candidate, string? path, out object admitted)
    {
        admitted = member;
        if (member is string text && !_charge(PlanTextWork.AdditionalUnits(text)))
        {
            return Exhausted;
        }

        var typeName = candidate?.RmTypeName ?? attribute.RmTypeName;
        if (ValueTypeOf(attribute, storage, candidate) is { } valueType)
        {
            return Shape(member, valueType, candidate, path is null ? null : path + "/", out admitted);
        }

        return IsScalarType(attribute, candidate, typeName) && attribute.ElementClrType.IsInstanceOfType(member) && storage.ElementClrType.IsInstanceOfType(member)
            ? null
            : Constraint("a populated member of the value is not of the type that the template selects");
    }
    // The admitted alternatives of a member: at most two are taken, which is enough to tell one from several.
    private static CObject[] Candidates(List<CAttribute> declarations) =>
        declarations
            .SelectMany(declaration => declaration.Children.Where(child =>
                child is not ArchetypeSlot && OpenEhrTarget.Upper(child.Occurrences) > 0 && OpenEhrTarget.Upper(declaration.Existence) > 0))
            .Take(2)
            .ToArray();

    // The concrete, non-pathable RM type whose shape a member is checked as (mirrors the builder); null for a scalar.
    private static RmValueTypeResolution? ValueTypeOf(RmAttributeInfo attribute, RmAttributeInfo storage, CObject? candidate) =>
        attribute.TryResolveValueType(candidate?.RmTypeName ?? attribute.RmTypeName, out var resolution)
            && !resolution.Logical.IsAbstract && !resolution.Logical.Conforms("PATHABLE")
            && storage.TryResolveValueType(resolution.Logical.RmName, out var storable)
            ? new RmValueTypeResolution(resolution.Logical, storable.Storage)
            : null;

    private sealed record Choice(CObject? Node, RmValueTypeResolution? Type, bool IsUsable);
}
