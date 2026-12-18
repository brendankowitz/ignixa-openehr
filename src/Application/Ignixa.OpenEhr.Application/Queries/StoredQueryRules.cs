// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// What the stored query handlers share: how they find the optional store port, how they read a name and a version
/// pattern, and the fixed problem texts. No text quotes a submitted value.
/// </summary>
/// <remarks>
/// The port is found by a type check on the injected <see cref="ITemplateStore"/>, not by injecting
/// <see cref="IStoredQueryStore"/> separately, for the reason <c>ListTemplatesHandler</c> gives for its port: the stored
/// queries must come from the same store as the templates, and a separately registered port could be a different
/// instance. A store decorator therefore keeps stored queries only if it implements the port itself.
/// </remarks>
internal static class StoredQueryRules
{
    public const string StoreNotSupported = "This server's storage does not support stored queries.";
    public const string NameNotValid = "The qualified query name is not valid.";
    public const string VersionNotValid = "The query version is not a valid SEMVER version or prefix.";
    public const string NotFound = "The tenant has no stored query with this name and version.";

    /// <summary>Returns the store's stored query port, or null when it has none.</summary>
    public static IStoredQueryStore? PortOf(ITemplateStore templates) => templates as IStoredQueryStore;

    public static OpenEhrResult<QualifiedQueryName> ParseName(string name) =>
        QualifiedQueryName.TryParse(name, out QualifiedQueryName? parsed)
            ? parsed
            : new OpenEhrProblem.Invalid([NameNotValid]);

    /// <summary>Reads a version pattern; null and empty select the latest version.</summary>
    public static OpenEhrResult<QueryVersionPattern> ParseVersion(string? version) =>
        QueryVersionPattern.TryParse(version, out QueryVersionPattern parsed)
            ? parsed
            : new OpenEhrProblem.Invalid([VersionNotValid]);
}
