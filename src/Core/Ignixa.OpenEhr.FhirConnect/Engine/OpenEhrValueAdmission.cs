// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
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
/// are refused rather than followed. Not thread-safe; one instance checks one value.
/// </remarks>
internal sealed class OpenEhrValueAdmission
{
    private const string NotAdmitted = "the value has a populated member that the template does not admit at this target";
    private const string Exhausted = "the conversion spends more planning work than allowed on openEHR values; this and later writes are not mapped";

    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, RmTypeInfo> _storageTypes = new(ReferenceEqualityComparer.Instance);
    private readonly long _budget;
    private long _work;

    private OpenEhrValueAdmission(long budget)
    {
        _budget = budget;
    }

    /// <summary>Checks <paramref name="value"/> for the leaf <paramref name="leaf"/>.</summary>
    /// <param name="budget">
    /// The planning steps the check may spend: two per template alternative of the leaf, charged before they are scanned,
    /// then one per value object and one per populated member, plus each additional started KiB of string payload.
    /// </param>
    /// <param name="hint">The RM type hint the builder needs to choose the leaf's alternative; null when it needs none.</param>
    /// <param name="work">The steps spent; past <paramref name="budget"/> the check stops at once.</param>
    /// <returns>
    /// Null when the builder takes the value; otherwise an issue code and a fixed, value-free message. The code is
    /// <see cref="FhirConnectIssueCodes.MappingLimit"/> when the budget ran out before the value was checked.
    /// </returns>
    public static (string Code, string Message)? Check(OpenEhrTarget leaf, object value, long budget, out string? hint, out long work)
    {
        hint = null;

        // Charged before the alternatives are scanned: once to resolve them, and once more to match a hint.
        work = 2L * Math.Max(1, leaf.LeafCandidates.Length);
        if (work > budget)
        {
            return (FhirConnectIssueCodes.MappingLimit, Exhausted);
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

        var choice = options[0];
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

        if (choice.Type is not { } selected)
        {
            if (value is string text && (work += PlanTextWork.AdditionalUnits(text)) > budget)
            {
                return (FhirConnectIssueCodes.MappingLimit, Exhausted);
            }

            return logical.ElementClrType != typeof(object) && logical.ElementClrType.IsInstanceOfType(value) && storage.ElementClrType.IsInstanceOfType(value)
                ? null
                : (FhirConnectIssueCodes.TemplateConstraint, "the value is not of the type the target holds");
        }

        var admission = new OpenEhrValueAdmission(budget - work);
        var finding = admission.Shape(value, selected, choice.Node);
        work += admission._work;
        if (finding is not null)
        {
            return (admission._work > admission._budget ? FhirConnectIssueCodes.MappingLimit : FhirConnectIssueCodes.TemplateConstraint, finding);
        }

        return RmValidator.Validate(value).Count == 0 ? null : (FhirConnectIssueCodes.TemplateConstraint, "the value breaks an RM rule of its type");
    }

    /// <summary>
    /// Counts, within <paramref name="budget"/>, the objects, populated members and text of an RM value that has no template
    /// constraint (a construction-context value), so a later full walk of it (RM validation) is paid for first.
    /// </summary>
    /// <returns>The steps counted; more than <paramref name="budget"/> when the walk stopped at the budget.</returns>
    public static long Measure(object value, long budget)
    {
        var work = 0L;
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(value);
        while (pending.TryPop(out var current) && work <= budget)
        {
            work++;
            if (current is string text)
            {
                work += PlanTextWork.AdditionalUnits(text);
                continue;
            }

            if (!RmTypeRegistry.TryGetByClrType(current.GetType(), out var type) || type.IsEnumeration || !visited.Add(current))
            {
                continue;
            }

            foreach (var attribute in type.Attributes)
            {
                if (attribute.Get(current) is not { } member)
                {
                    continue;
                }

                work++;
                if (member is IEnumerable items and not string)
                {
                    foreach (var item in items)
                    {
                        if (++work > budget)
                        {
                            return work;
                        }

                        if (item is not null)
                        {
                            pending.Push(item);
                        }
                    }
                }
                else
                {
                    pending.Push(member);
                }
            }
        }

        return work;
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

    private string? Shape(object value, RmValueTypeResolution selected, CObject? constraint)
    {
        if (++_work > _budget)
        {
            return Exhausted;
        }

        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out var source) || (source != selected.Logical && source != selected.Storage))
        {
            return "the value is not of the RM type that the template selects at this target";
        }

        if (selected.Logical.IsEnumeration)
        {
            return null;
        }

        if (_ancestors.Count == 128 || !_ancestors.Add(value))
        {
            return "the value is cyclic or nested too deeply";
        }

        if (!_storageTypes.TryAdd(value, selected.Storage) && _storageTypes[value] != selected.Storage)
        {
            return "a part of the value is shared between members of incompatible types";
        }

        foreach (var attribute in source.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            if (++_work > _budget)
            {
                return Exhausted;
            }

            if (selected.Logical.FindAttribute(attribute.Name) is not { } logical || selected.Storage.FindAttribute(attribute.Name) is not { } storage)
            {
                return NotAdmitted;
            }

            if (Attribute(member, selected.Logical, logical, storage, constraint) is { } finding)
            {
                return finding;
            }
        }

        _ancestors.Remove(value);
        return null;
    }

    private string? Attribute(object member, RmTypeInfo owner, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? constraint)
    {
        var declarations = Declarations(constraint, attribute.Name);
        var candidates = declarations
            .SelectMany(declaration => declaration.Children.Where(child =>
                child is not ArchetypeSlot && OpenEhrTarget.Upper(child.Occurrences) > 0 && OpenEhrTarget.Upper(declaration.Existence) > 0))
            .Take(2)
            .ToArray();
        if (candidates.Any(candidate => candidate is ArchetypeInternalRef))
        {
            return "the template constrains a populated member of the value through an internal reference, which is not followed";
        }

        if (candidates.Length > 1)
        {
            return "a populated member of the value has several template alternatives";
        }

        var candidate = candidates.SingleOrDefault();
        if (candidate is null && !AllowsTerminalWithoutChild(owner, attribute, constraint, declarations))
        {
            return NotAdmitted;
        }

        if (!attribute.IsContainer)
        {
            return Member(member, attribute, storage, candidate);
        }

        if (attribute.ContainerType is not "List" || member is not IList list || candidate is null)
        {
            return NotAdmitted;
        }

        var capacity = Math.Min(OpenEhrTarget.Upper(candidate.Occurrences), attribute.CardinalityUpper ?? int.MaxValue);
        var templateCapacity = declarations
            .Where(declaration => declaration.Children.Any(child => ReferenceEquals(child, candidate)) && OpenEhrTarget.Upper(declaration.Existence) > 0)
            .Max(declaration => declaration.Cardinality is { } cardinality ? OpenEhrTarget.Upper(cardinality.Interval) : int.MaxValue);
        if (list.Count > Math.Min(capacity, templateCapacity))
        {
            return "a populated list of the value has more members than the template allows";
        }

        foreach (var item in list)
        {
            if (++_work > _budget)
            {
                return Exhausted;
            }

            if (item is null)
            {
                return "a list of the value has a null member";
            }

            if (Member(item, attribute, storage, candidate) is { } finding)
            {
                return finding;
            }
        }

        return null;
    }

    private string? Member(object member, RmAttributeInfo attribute, RmAttributeInfo storage, CObject? candidate)
    {
        if (member is string text && (_work += PlanTextWork.AdditionalUnits(text)) > _budget)
        {
            return Exhausted;
        }

        var typeName = candidate?.RmTypeName ?? attribute.RmTypeName;
        if (attribute.TryResolveValueType(typeName, out var resolution)
            && !resolution.Logical.IsAbstract && !resolution.Logical.Conforms("PATHABLE")
            && storage.TryResolveValueType(resolution.Logical.RmName, out var storable))
        {
            return Shape(member, new RmValueTypeResolution(resolution.Logical, storable.Storage), candidate);
        }

        return IsScalarType(attribute, candidate, typeName) && attribute.ElementClrType.IsInstanceOfType(member) && storage.ElementClrType.IsInstanceOfType(member)
            ? null
            : "a populated member of the value is not of the type that the template selects";
    }

    private sealed record Choice(CObject? Node, RmValueTypeResolution? Type, bool IsUsable);
}
