// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// A vendored XML sample that is not valid canonical XML for a reason other than its namespace version or its element order.
/// </summary>
/// <param name="Path">The path relative to <c>vendor/openehr-cnf-templates</c>, with forward slashes.</param>
/// <param name="Defect">What is wrong with the file, and the schema rule it breaks.</param>
/// <param name="ReaderError">The error the reader refuses it with, or null when it is read.</param>
/// <param name="SchemaDiagnostics">The schema diagnostics, without positions, of the file as read and written back in XSD order.</param>
internal sealed record InvalidXmlSample(string Path, string Defect, string? ReaderError, IReadOnlyList<string> SchemaDiagnostics);
