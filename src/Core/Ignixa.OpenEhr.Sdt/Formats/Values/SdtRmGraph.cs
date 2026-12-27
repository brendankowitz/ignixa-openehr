// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The typed walk over an RM graph that the writer's preflight and a decoded canonical fragment share: every RM object
/// reachable through registered attributes, with an explicit stack, each object, member and item charged one work unit
/// before it is visited. Each object must be of a registered type (an unknown subclass would be lost; <c>unrepresentable</c>),
/// none may be its own ancestor (<c>cycle</c>) nor deeper than the given depth (<c>depth-limit</c>), and the identifiers
/// a simplified format reads as such (a locatable's <c>archetype_node_id</c>, an <c>ARCHETYPE_ID</c>'s and a
/// <c>TERMINOLOGY_ID</c>'s value, a <c>CODE_PHRASE</c>'s <c>code_string</c>) are at most
/// <see cref="SdtIdentifiers.MaxLength"/> at every depth, containers included (<c>value-limit</c>). The type comes from
/// the object, never from a JSON member name. Shared subgraphs are walked, and charged, once per path.
/// </summary>
internal static class SdtRmGraph
{
    public static void Check(object root, SdtLedger ledger, int maxDepth, int? ordinal)
    {
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(object Value, int Depth, bool Exit)>();
        pending.Push((root, 1, false));
        while (pending.TryPop(out (object Value, int Depth, bool Exit) current))
        {
            if (current.Exit)
            {
                active.Remove(current.Value);
                continue;
            }

            ledger.ChargeWork(1, ordinal);
            if (current.Depth > maxDepth)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal);
            }

            if (!RmTypeRegistry.TryGetByClrType(current.Value.GetType(), out RmTypeInfo? info))
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal);
            }

            if (!active.Add(current.Value))
            {
                throw SdtRefusals.Refuse(SdtIssueCodes.Cycle, SdtIssueCodes.CycleMessage, ordinal);
            }

            SdtIdentifiers.CheckValue(Identifier(current.Value), ordinal);
            pending.Push((current.Value, current.Depth, true));
            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                ledger.ChargeWork(1, ordinal);
                if (attribute.Get(current.Value) is not { } member || IsLeaf(member))
                {
                    continue;
                }

                IEnumerable items = member switch
                {
                    IDictionary dictionary => dictionary.Values,
                    IEnumerable enumerable => enumerable,
                    _ => new[] { member },
                };
                foreach (object? item in items)
                {
                    ledger.ChargeWork(1, ordinal);
                    if (item is not null && !IsLeaf(item))
                    {
                        pending.Push((item, current.Depth + 1, false));
                    }
                }
            }
        }
    }

    private static string? Identifier(object value) => value switch
    {
        Locatable locatable => locatable.ArchetypeNodeId,
        ArchetypeId archetypeId => archetypeId.Value,
        TerminologyId terminologyId => terminologyId.Value,
        CodePhrase phrase => phrase.CodeString,
        _ => null,
    };

    private static bool IsLeaf(object member) => member is string or byte[] || member.GetType().IsValueType;
}
