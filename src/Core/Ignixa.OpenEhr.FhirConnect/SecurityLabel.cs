// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// One FHIR security label (a <c>meta.security</c> Coding) the destination carries, identified by its exact system and
/// code. Equality is ordinal and case-sensitive on both: there is no wildcard, no entry for a system alone, and no match
/// on a display or a version.
/// </summary>
public sealed record SecurityLabel
{
    /// <summary>Creates a label.</summary>
    /// <param name="system">The code system URI, as it appears in the source.</param>
    /// <param name="code">The code, as it appears in the source.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument is empty or only white space.</exception>
    public SecurityLabel(string system, string code)
    {
        System = system;
        Code = code;
    }

    /// <summary>Gets the code system URI, compared ordinally; never null or blank.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    /// <exception cref="ArgumentException">Set to empty or only white space.</exception>
    public string System
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            field = value;
        }
    }

    /// <summary>Gets the code, compared ordinally; never null or blank.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    /// <exception cref="ArgumentException">Set to empty or only white space.</exception>
    public string Code
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            field = value;
        }
    }
}
