// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;
using Ignixa.OpenEhr.Rm.Generator.Bmm;
using Ignixa.OpenEhr.Rm.Generator.Emit;
using Ignixa.OpenEhr.Rm.Generator.Model;

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>Generates the C# for the openEHR RM (<c>Ignixa.OpenEhr.Rm/Generated</c>) from BMM schemas.</summary>
public static class RmCodeGenerator
{
    /// <summary>The root schema; its includes (BASE) are resolved from the same folder.</summary>
    public const string RootSchemaId = "openehr_rm_1.1.0";

    /// <summary>
    /// Generates every file of the <c>Generated/</c> folder. Output is deterministic: no timestamps or
    /// machine paths, ordinal ordering, <c>\n</c> line endings and a final newline.
    /// </summary>
    /// <param name="bmmDirectory">Folder holding <c>&lt;schema id&gt;.bmm.json</c> files.</param>
    /// <returns>File contents keyed by path relative to <c>Generated/</c>, with forward slashes.</returns>
    public static IReadOnlyDictionary<string, string> Generate(string bmmDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bmmDirectory);

        var model = RmModelBuilder.Build(BmmSchemaLoader.Load(bmmDirectory, RootSchemaId));
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var rmClass in model.Classes.Values)
        {
            var file = ClassFileEmitter.Emit(model, rmClass);
            if (!files.TryAdd(file.Key, file.Value))
            {
                throw new InvalidOperationException($"Two generated files map to {file.Key}.");
            }
        }

        var registry = RegistryEmitter.Emit(model);
        files.Add(registry.Key, registry.Value);

        return new ReadOnlyDictionary<string, string>(files);
    }
}
