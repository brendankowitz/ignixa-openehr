// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Frozen;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Creates the mutable collection shapes used by RM registry setters without runtime activation.</summary>
internal static class RmCollectionFactory
{
    // The registry coverage test detects new shapes that need an explicit constructor.
    private static readonly FrozenDictionary<Type, Func<ICollection>> Constructors = new KeyValuePair<Type, Func<ICollection>>[]
    {
        ListOf<Activity>(),
        ListOf<Attestation>(),
        ListOf<AuditDetails>(),
        ListOf<Cluster>(),
        ListOf<ContentItem>(),
        ListOf<DvCodedText>(),
        ListOf<DvEhrUri>(),
        ListOf<DvIdentifier>(),
        ListOf<DvParsable>(),
        ListOf<DvText>(),
        ListOf<Element>(),
        ListOf<Event<ItemList>>(),
        ListOf<Event<ItemSingle>>(),
        ListOf<Event<ItemStructure>>(),
        ListOf<Event<ItemTable>>(),
        ListOf<Event<ItemTree>>(),
        ListOf<ExtractChapter>(),
        ListOf<ExtractEntityManifest>(),
        ListOf<ExtractItem>(),
        ListOf<ExtractParticipation>(),
        ListOf<Folder>(),
        ListOf<HierObjectId>(),
        ListOf<Item>(),
        ListOf<Link>(),
        ListOf<ObjectRef>(),
        ListOf<ObjectVersionId>(),
        ListOf<OriginalVersion<Composition>>(),
        ListOf<OriginalVersion<EhrAccess>>(),
        ListOf<OriginalVersion<EhrStatus>>(),
        ListOf<OriginalVersion<Folder>>(),
        ListOf<OriginalVersion<object>>(),
        ListOf<Participation>(),
        ListOf<ReferenceRange<DvOrdered>>(),
        ListOf<RevisionHistoryItem>(),
        ListOf<string>(),
        ListOf<TermMapping>(),
        ListOf<Version<XContribution>>(),
        ListOf<ViewItem>(),
        ListOf<XContribution>(),
        HashOf<ResourceDescriptionItem>(),
        HashOf<string>(),
        HashOf<TranslationDetails>(),
    }.ToFrozenDictionary();

    public static ICollection? Create(RmAttributeInfo attribute) =>
        Constructors.GetValueOrDefault(attribute.ClrType)?.Invoke();

    private static KeyValuePair<Type, Func<ICollection>> ListOf<T>() =>
        new(typeof(List<T>), static () => new List<T>());

    private static KeyValuePair<Type, Func<ICollection>> HashOf<T>() =>
        new(typeof(Dictionary<string, T>), static () => new Dictionary<string, T>(StringComparer.Ordinal));
}
