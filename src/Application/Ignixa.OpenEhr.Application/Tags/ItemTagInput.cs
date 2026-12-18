// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// One tag of a <c>PUT .../tags</c> body as the Api read it (<c>{key, value?, target_path?}</c>): nothing is checked yet,
/// so any member may be missing, empty or invalid, and <see cref="SetItemTagsHandler"/> answers each such tag with a fixed
/// sentence. A <see cref="TargetPath"/> of <c>""</c> means the whole target, as a missing one does (the ITS-REST EHR_STATUS
/// example returns <c>target_path: ''</c>).
/// </summary>
/// <param name="Key">The tag key.</param>
/// <param name="Value">The tag value, or null for none.</param>
/// <param name="TargetPath">The archetype path of the tagged item inside the target, or null or empty for the whole target.</param>
public sealed record ItemTagInput(string? Key, string? Value, string? TargetPath);
