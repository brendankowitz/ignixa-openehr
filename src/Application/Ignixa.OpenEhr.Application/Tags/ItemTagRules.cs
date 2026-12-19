// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// What the item tag handlers share: how they find the optional store port, how they read a tag list from a body and a
/// target from a <c>uid_based_id</c>, how they answer an EHR or target that is not there, and the fixed problem texts. No
/// text quotes a submitted value.
/// </summary>
/// <remarks>
/// The port is found by a type check on the injected <see cref="IVersionedObjectStore"/>, not by injecting
/// <see cref="IItemTagStore"/> separately, so the tags come from the same store as the versioned objects they tag; a store
/// decorator therefore keeps item tags only if it implements the port itself. The store checks the EHR and the target
/// atomically with its read or write, so the handlers do not look first; the one thing they check themselves is the EHR
/// of a <c>uid_based_id</c> that can name no stored target, which is not found after the EHR is.
/// </remarks>
internal static class ItemTagRules
{
    public const string StoreNotSupported = "This server's storage does not support item tags.";
    public const string KeyNotFound = "The target has no tag with this key.";

    private const string TagMissing = "The tag is missing.";
    private const string KeyMissing = "The key is required and must not be empty.";
    private const string KeyWhitespace = "The key must not have leading or trailing whitespace.";
    private const string ValueEmpty = "The value, when given, must not be empty.";
    private const string PathNotValid = "The target_path is not a valid archetype path.";
    private const string Duplicate = "Another tag has the same key and target_path.";

    private static readonly string TooManyTags = $"tags: A target has at most {IItemTagStore.MaxTagsPerTarget} tags.";

    /// <summary>Returns the store's item tag port, or null when it has none.</summary>
    public static IItemTagStore? PortOf(IVersionedObjectStore versionedObjects) => versionedObjects as IItemTagStore;

    /// <summary>
    /// Refuses a request kind the tag API does not tag: the routes name a composition or the EHR_STATUS, so any other kind
    /// (a FOLDER included, the directory having no tag route) is a caller's programmer error.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is neither a composition nor an EHR_STATUS.</exception>
    public static void ThrowIfNotTaggable(VersionedObjectKind kind)
    {
        if (kind is not (VersionedObjectKind.Composition or VersionedObjectKind.EhrStatus))
        {
            throw new ArgumentException("Only a composition or an EHR_STATUS is tagged.", nameof(kind));
        }
    }

    /// <summary>
    /// Gets the stored target a <c>uid_based_id</c> names: the versioned object, or the version (its object id rebuilt in the
    /// canonical lower-case form the store keeps), or null when it names nothing the server can store (see
    /// <see cref="UidBasedTarget"/>, and a branch version, which is never stored).
    /// </summary>
    public static ItemTagTarget? TargetOf(VersionedObjectKind kind, UidBasedTarget uid)
    {
        if (uid.ObjectUid is not { } objectUid)
        {
            return null;
        }

        if (uid.VersionUid is not { } versionUid)
        {
            return new ItemTagTarget(kind, objectUid);
        }

        return versionUid.IsBranch
            ? null
            : new ItemTagTarget(kind, objectUid, CanonicalVersionUid.Of(objectUid, versionUid).Value);
    }

    /// <summary>
    /// Reads the tags of a body. Every tag is checked and each failure listed, prefixed <c>tags[i]: </c> with the tag's
    /// index; a list over <see cref="IItemTagStore.MaxTagsPerTarget"/> is refused whole, unread. An empty target path is
    /// the whole target, so it becomes none.
    /// </summary>
    public static OpenEhrResult<IReadOnlyList<ItemTag>> ReadTags(IReadOnlyList<ItemTagInput> inputs)
    {
        if (inputs.Count > IItemTagStore.MaxTagsPerTarget)
        {
            return new OpenEhrProblem.Invalid([TooManyTags]);
        }

        List<string> errors = [];
        List<ItemTag> tags = [];
        HashSet<(string Key, string? TargetPath)> seen = [];
        for (int i = 0; i < inputs.Count; i++)
        {
            ItemTagInput? input = inputs[i];
            string? targetPath = input?.TargetPath is { Length: 0 } ? null : input?.TargetPath;
            string[] problems = input is null ? [TagMissing] : Problems(input, targetPath);
            if (problems.Length > 0)
            {
                errors.AddRange(problems.Select(problem => $"tags[{i}]: {problem}"));
                continue;
            }

            var tag = new ItemTag(input!.Key!, input.Value, targetPath);
            if (seen.Add((tag.Key, tag.TargetPath)))
            {
                tags.Add(tag);
            }
            else
            {
                errors.Add($"tags[{i}]: {Duplicate}");
            }
        }

        return errors.Count > 0 ? new OpenEhrProblem.Invalid(errors) : tags;
    }

    /// <summary>
    /// Runs <paramref name="operation"/> on <paramref name="target"/> and answers the tags it returns, or the problem for the
    /// EHR or target the store did not find. A null target names nothing storable, so the EHR is checked and then the target
    /// is not found, without calling the store.
    /// </summary>
    public static async Task<OpenEhrResult<IReadOnlyList<ItemTagRecord>>> RunAsync(
        IEhrStore ehrs,
        TenantId tenantId,
        Guid ehrId,
        VersionedObjectKind kind,
        ItemTagTarget? target,
        Func<ItemTagTarget, Task<ItemTagResult>> operation,
        CancellationToken cancellationToken)
    {
        if (target is null)
        {
            return await ehrs.GetAsync(tenantId, ehrId, cancellationToken) is null
                ? new OpenEhrProblem.EhrNotFound(ehrId)
                : TargetNotFound(kind);
        }

        return await operation(target) switch
        {
            ItemTagResult.TagList found => new OpenEhrResult<IReadOnlyList<ItemTagRecord>>(found.Records),
            ItemTagResult.EhrNotFound => new OpenEhrProblem.EhrNotFound(ehrId),
            ItemTagResult.TargetNotFound => TargetNotFound(kind),
            ItemTagResult.KeyNotFound => new OpenEhrProblem.NotFound(KeyNotFound),
            var other => throw new InvalidOperationException($"Unknown item tag result {other.GetType().Name}."),
        };
    }

    public static IReadOnlyList<ItemTagView> Views(IReadOnlyList<ItemTagRecord> records) => [.. records.Select(ItemTagView.From)];

    public static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static OpenEhrProblem.NotFound TargetNotFound(VersionedObjectKind kind) =>
        new($"The EHR has no {VersionedObjectReader.Describe(kind)} with this uid.");

    private static string[] Problems(ItemTagInput input, string? targetPath) =>
        [.. KeyProblem(input.Key), .. ValueProblem(input.Value), .. PathProblem(targetPath)];

    private static string[] KeyProblem(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return [KeyMissing];
        }

        if (char.IsWhiteSpace(key[0]) || char.IsWhiteSpace(key[^1]))
        {
            return [KeyWhitespace];
        }

        return TextProblem(key, "key", ItemTag.MaxKeyLength);
    }

    private static string[] ValueProblem(string? value) =>
        value is null ? [] : value.Length == 0 ? [ValueEmpty] : TextProblem(value, "value", ItemTag.MaxValueLength);

    private static string[] PathProblem(string? targetPath)
    {
        if (targetPath is null)
        {
            return [];
        }

        string[] problem = TextProblem(targetPath, "target_path", ItemTag.MaxTargetPathLength);
        return problem.Length > 0 || ArchetypePath.TryParse(targetPath, out _) ? problem : [PathNotValid];
    }

    private static string[] TextProblem(string text, string name, int maxLength)
    {
        if (text.Any(char.IsControl))
        {
            return [$"The {name} must not contain control characters."];
        }

        return text.Length > maxLength ? [$"The {name} must be at most {maxLength} characters."] : [];
    }
}
