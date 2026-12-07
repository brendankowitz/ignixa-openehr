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
/// <param name="ContextualAttribute">
/// Set for a rule that holds only in a context: <see cref="AppliesTo"/> then selects the context attribute (for example
/// <c>DV_PERIODIC_TIME_SPECIFICATION.value</c>), and the rule constrains the attribute of that name on the context
/// attribute's value (its <c>formalism</c>). It is checked when that attribute itself is visited, so the issue keeps the
/// value's attribute order and is reported at the attribute's own path (<c>/value/formalism</c>).
/// </param>
internal sealed record RmInvariant(
    string Rule,
    string Violation,
    bool IsObjectInvariant,
    Func<RmTypeInfo, RmAttributeInfo?, bool> AppliesTo,
    Func<object, object?, bool> Holds,
    string? ContextualAttribute = null)
{
    /// <summary>A rule on the non-null value of <paramref name="attribute"/> of <paramref name="ownerRmType"/> and its descendants.</summary>
    public static RmInvariant OnValue(string rule, string ownerRmType, string attribute, string violation, Func<object, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == attribute && type.Conforms(ownerRmType), (_, value) => holds(value!));

    /// <summary>
    /// A rule on a non-null attribute value that also needs its owner (for invariants that relate attributes). Every type
    /// conforming to <paramref name="ownerRmType"/> must be a CLR <typeparamref name="TOwner"/>; a test guards that.
    /// </summary>
    public static RmInvariant OnValue<TOwner>(string rule, string ownerRmType, string attribute, string violation, Func<TOwner, object, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == attribute && type.Conforms(ownerRmType), (owner, value) => holds((TOwner)owner, value!));

    /// <summary>
    /// A rule on the non-null value of attribute <paramref name="attribute"/> of whatever object is the value of
    /// <paramref name="contextAttribute"/> of <paramref name="contextOwnerRmType"/>; see <see cref="ContextualAttribute"/>.
    /// </summary>
    public static RmInvariant InContext(
        string rule, string contextOwnerRmType, string contextAttribute, string attribute, string violation, Func<object, bool> holds) =>
        new(rule, violation, false, (type, a) => a?.Name == contextAttribute && type.Conforms(contextOwnerRmType), (_, value) => holds(value!), attribute);

    /// <summary>A rule on the non-null value of every attribute declared with the BMM type <paramref name="attributeRmType"/>.</summary>
    public static RmInvariant OnValueOfType(string rule, string attributeRmType, string violation, Func<object, bool> holds) =>
        new(rule, violation, false, (_, a) => a?.RmTypeName == attributeRmType, (_, value) => holds(value!));

    /// <summary>A rule on a whole object of <paramref name="ownerRmType"/> or a descendant, read as a CLR <typeparamref name="TOwner"/>.</summary>
    public static RmInvariant OnObject<TOwner>(string rule, string ownerRmType, string violation, Func<TOwner, bool> holds) =>
        new(rule, violation, true, (type, a) => a is null && type.Conforms(ownerRmType), (owner, _) => holds((TOwner)owner));
}
