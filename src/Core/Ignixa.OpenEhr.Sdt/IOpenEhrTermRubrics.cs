// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Supplies the display text of openEHR terminology codes, which the library does not bundle.</summary>
public interface IOpenEhrTermRubrics
{
    /// <summary>Returns the rubric of the openEHR <paramref name="code"/> in <paramref name="language"/>, or <see langword="null"/> when unknown.</summary>
    string? Rubric(string code, string language);
}
