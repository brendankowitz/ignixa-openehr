// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// Checks an RM object against a logical type when its CLR storage may be wider (design section 6): a
/// <c>DvInterval&lt;DvOrdered&gt;</c> is a logical <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c> only when each bound is a
/// <c>DV_QUANTITY</c>. Registry metadata only; no reflection.
/// </summary>
internal static class SdtLogicalTypes
{
    /// <summary>
    /// True when <paramref name="value"/>'s registered type conforms to <paramref name="logical"/>, or is a wider closure of
    /// the same generic class whose members the logical closure narrows each conform to their logical type, recursively.
    /// </summary>
    public static bool Conforms(object value, RmTypeInfo logical, SdtLedger ledger)
    {
        ledger.ChargeWork(1);
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? actual))
        {
            return false;
        }

        if (actual.Conforms(logical.RmName))
        {
            return true;
        }

        if (actual.RmGenericName != logical.RmGenericName)
        {
            return false;
        }

        ledger.ChargeWork(logical.Attributes.Count);
        foreach (RmAttributeInfo attribute in logical.Attributes)
        {
            RmAttributeInfo? stored = actual.FindAttribute(attribute.Name);
            if (stored is null || stored.RmTypeName == attribute.RmTypeName || stored.Get(value) is not { } member)
            {
                continue;
            }

            if (!RmTypeRegistry.TryGet(attribute.RmTypeName, out RmTypeInfo? memberType) || !MembersConform(member, attribute.IsContainer, memberType, ledger))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MembersConform(object member, bool isContainer, RmTypeInfo memberType, SdtLedger ledger)
    {
        if (!isContainer)
        {
            return Conforms(member, memberType, ledger);
        }

        foreach (object? item in (IEnumerable)member)
        {
            if (item is null || !Conforms(item, memberType, ledger))
            {
                return false;
            }
        }

        return true;
    }
}
