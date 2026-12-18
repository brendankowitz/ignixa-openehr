// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain;

/// <summary>The kinds of versioned object the server stores.</summary>
public enum VersionedObjectKind
{
    /// <summary>A COMPOSITION.</summary>
    Composition = 1,

    /// <summary>An EHR_STATUS.</summary>
    EhrStatus = 2,

    /// <summary>
    /// A FOLDER: the EHR's directory (<c>EHR.directory</c>), at most one per EHR. Only a store that implements
    /// <see cref="IFolderStore"/> is given or asked for one.
    /// </summary>
    Folder = 3,
}
