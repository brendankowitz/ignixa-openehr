// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A node's aqlPath (design C.4) with the same path minus its name predicates, which is the form template default
/// values are matched on. Both are built together by <see cref="WebTemplatePaths.Child"/>, so the name-free form never
/// has to be recovered by parsing the written path. The name-free form is never written out and is no longer than the
/// path, so only the path is charged as text.
/// </summary>
/// <param name="Text">The aqlPath as written.</param>
/// <param name="NameFree">The aqlPath without its <c>,'name'</c> predicates; the same string as <paramref name="Text"/> when it has none.</param>
internal readonly record struct WebTemplatePath(string Text, string NameFree)
{
    /// <summary>The path of the template root: empty.</summary>
    public static WebTemplatePath Root { get; } = new(string.Empty, string.Empty);

    /// <summary>Gets whether the path has a name predicate: the name-free form is the path with them removed, so only then is it shorter.</summary>
    public bool HasNames => NameFree.Length != Text.Length;
}
