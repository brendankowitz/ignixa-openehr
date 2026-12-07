// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// One rule <see cref="RmValidator.Validate"/> checks beyond the structural ones: either on the non-null value of an
/// attribute (reported at the attribute's path) or on a whole object (reported at the object's path).
/// </summary>
/// <param name="Rule">The <see cref="RmValidationRules"/> id.</param>
/// <param name="Violation">Completes the issue message after the subject, e.g. <c>is not a valid ISO 8601 date</c>.</param>
/// <param name="IsObjectInvariant">True when the rule is about the whole object; <see cref="Holds"/> then gets a null value.</param>
/// <param name="AppliesTo">Whether the rule applies to an attribute (or, for object invariants, to a type, with a null attribute).</param>
/// <param name="Holds">Whether the rule holds for the owning object and the attribute's non-null value.</param>
/// <param name="NestedAttribute">
/// When the rule constrains an attribute of the value rather than the value itself, its name: the issue is reported one
/// level deeper (<c>/timing/value/formalism</c>), owned by <paramref name="NestedOwnerRmType"/>.
/// </param>
/// <param name="NestedOwnerRmType">The RM type that declares <paramref name="NestedAttribute"/>.</param>
internal sealed record RmInvariant(
    string Rule,
    string Violation,
    bool IsObjectInvariant,
    Func<RmTypeInfo, RmAttributeInfo?, bool> AppliesTo,
    Func<object, object?, bool> Holds,
    string? NestedAttribute = null,
    string? NestedOwnerRmType = null)
{
    /// <summary>A rule on the non-null value of <paramref name="attribute"/> of <paramref name="ownerRmType"/> and its descendants.</summary>
    public static RmInvariant OnValue(string rule, string ownerRmType, string attribute, string violation, Func<object, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == attribute && type.Conforms(ownerRmType), (_, value) => holds(value!));

    /// <summary>A rule on a non-null attribute value that also needs its owner (for invariants that relate attributes).</summary>
    public static RmInvariant OnValue<TOwner>(string rule, string ownerRmType, string attribute, string violation, Func<TOwner, object, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == attribute && type.Conforms(ownerRmType) && IsStorable<TOwner>(type), (owner, value) => holds((TOwner)owner, value!));

    /// <summary>
    /// A rule on attribute <paramref name="nestedAttribute"/> of the non-null value of <paramref name="attribute"/>, which only
    /// holds in the context of <paramref name="ownerRmType"/>; reported at the nested attribute's path.
    /// </summary>
    public static RmInvariant OnNestedValue<TValue>(
        string rule, string ownerRmType, string attribute, string nestedOwnerRmType, string nestedAttribute, string violation, Func<TValue, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == attribute && type.Conforms(ownerRmType), (_, value) => value is not TValue nested || holds(nested), nestedAttribute, nestedOwnerRmType);

    /// <summary>A rule on the non-null value of every attribute declared with the BMM type <paramref name="attributeRmType"/>.</summary>
    public static RmInvariant OnValueOfType(string rule, string attributeRmType, string violation, Func<object, bool> holds) =>
        new(rule, violation, false, (_, a) => a?.RmTypeName == attributeRmType, (_, value) => holds(value!));

    /// <summary>A rule on a whole object of <paramref name="ownerRmType"/> or a descendant.</summary>
    public static RmInvariant OnObject<TOwner>(string rule, string ownerRmType, string violation, Func<TOwner, bool> holds) =>
        new(rule, violation, true, (type, a) => a is null && type.Conforms(ownerRmType) && IsStorable<TOwner>(type), (owner, _) => holds((TOwner)owner));

    // The generated classes mirror RM single inheritance, so an RM-conforming type is a TOwner. Should the generator ever
    // break that, fail when the index is built rather than with an InvalidCastException in the middle of a validation.
    private static bool IsStorable<TOwner>(RmTypeInfo type) =>
        typeof(TOwner).IsAssignableFrom(type.ClrType)
            ? true
            : throw new InvalidOperationException($"RM type {type.RmName} ({type.ClrType}) conforms to a rule owner but is not a {typeof(TOwner)}.");
}
