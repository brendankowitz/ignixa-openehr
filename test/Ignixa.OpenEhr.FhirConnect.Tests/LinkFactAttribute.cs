// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>A fact that needs file-system links; it is skipped, with the reason, where the OS cannot create them.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LinkFactAttribute : FactAttribute
{
    public LinkFactAttribute(bool fileLink = false)
    {
        FileLink = fileLink;
        var problem = fileLink ? FileSystemLinks.FileLinksUnavailable : FileSystemLinks.DirectoryLinksUnavailable;
        if (problem is not null)
        {
            Skip = problem;
        }
    }

    /// <summary>Gets a value indicating whether the test needs a file link rather than a directory link.</summary>
    public bool FileLink { get; }
}
