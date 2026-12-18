// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// Deep copies of the small RM values context resolution builds (parties, participations, links, codes), through the
/// registry's generated accessors only: every registered object and list is new, strings and boxed scalars are shared
/// as they are immutable, octets are copied. Each copied object is charged as a node (<c>node-limit</c>) and each
/// string as its text (<c>text-limit</c>) before it is taken, so a default fanned out to many targets is paid for
/// every copy: the output carries every copy even where memory shares one.
/// </summary>
internal static class SdtRmCopy
{
    public static object Clone(object value, SdtLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(ledger);
        switch (value)
        {
            case string text:
                ledger.ChargeText(text.Length);
                return text;
            case byte[] octets:
                ledger.ChargeWork(1 + SdtLedger.ScanUnits(octets.Length));
                return octets.Clone();
        }

        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out RmTypeInfo? type))
        {
            return value;
        }

        ledger.ChargeNode();
        object copy = type.Create();
        foreach (RmAttributeInfo attribute in type.Attributes)
        {
            if (attribute.Get(value) is not { } member)
            {
                continue;
            }

            attribute.Set(copy, attribute.IsContainer ? CloneList((IList)member, (IList)attribute.CreateContainer(), ledger) : Clone(member, ledger));
        }

        return copy;
    }

    /// <summary>Copies every item of <paramref name="source"/> into <paramref name="target"/>, a new registered container.</summary>
    public static IList CloneList(IList source, IList target, SdtLedger ledger)
    {
        ledger.ChargeWork(source.Count);
        foreach (object? item in source)
        {
            target.Add(item is null ? null : Clone(item, ledger));
        }

        return target;
    }
}
