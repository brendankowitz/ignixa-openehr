// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// A template as the <see cref="TemplateCatalog"/> holds it: its parse and the <see cref="TemplateRevision"/> of the stored
/// text it was parsed from, so a writer states the revision of exactly the text it validated against.
/// </summary>
internal sealed record CatalogTemplate(OperationalTemplate Template, TemplateRevision Revision);
