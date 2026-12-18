// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// The bounds of a directory FOLDER a create or update may commit (<see cref="CreateDirectoryCommand"/>,
/// <see cref="UpdateDirectoryCommand"/>): its nesting depth, the items of each folder and the folders in all. They are
/// checked before the content is copied or serialised, so a directory over a bound costs a bounded walk and is refused
/// (<see cref="OpenEhrProblem.Unprocessable"/>, a fixed sentence naming the bound) with nothing committed. The module
/// registers one instance unless the host registered its own; the host does not bind it from configuration yet (the Web
/// owner binds it later), so until then every bound keeps its default. The values are read when each request is handled.
/// </summary>
public sealed class DirectoryGuardrailOptions
{
    /// <summary>
    /// Gets or sets the deepest a directory may nest: the root FOLDER is depth 1, its sub-folders depth 2, and so on.
    /// Default 32.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int MaxDepth
    {
        get;
        set => field = RequirePositive(value);
    } = 32;

    /// <summary>Gets or sets the most items (OBJECT_REFs) one FOLDER may hold. Default 1000.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int MaxItemsPerFolder
    {
        get;
        set => field = RequirePositive(value);
    } = 1000;

    /// <summary>Gets or sets the most FOLDERs a directory may hold, its root included. Default 1000.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is zero or negative.</exception>
    public int MaxFolders
    {
        get;
        set => field = RequirePositive(value);
    } = 1000;

    private static int RequirePositive(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(value));
        return value;
    }
}
