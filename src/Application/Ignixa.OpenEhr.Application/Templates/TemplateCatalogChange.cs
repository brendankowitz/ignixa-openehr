// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// A change to the template store that will publish its parse to the <see cref="TemplateCatalog"/>, begun
/// (<see cref="TemplateCatalog.BeginChange"/>) before the store is changed: it remembers how many evictions the catalog had
/// made then, so <see cref="TemplateCatalog.Warm"/> can tell whether any eviction (a newer change's) came after it.
/// </summary>
internal readonly record struct TemplateCatalogChange(long Evictions);