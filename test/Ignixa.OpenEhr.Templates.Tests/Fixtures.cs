// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Access to the vendored openEHR CNF templates, copied to <c>cnf/</c> in the test output. Fixture names
/// are '/'-separated relative paths so test data reads the same on Windows and Linux.
/// </summary>
internal static class Fixtures
{
    public const int ExpectedValidCount = 32;

    public const int ExpectedInvalidCount = 18;

    public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "cnf");

    public static IReadOnlyList<string> Valid { get; } = Enumerate("valid_templates");

    public static IReadOnlyList<string> Invalid { get; } = Enumerate("invalid_templates");

    public static TheoryData<string> ValidNames => new(Valid);

    public static string FullPath(string name) => Path.Combine([Root, .. name.Split('/')]);

    public static OperationalTemplate Parse(string name)
    {
        using var stream = File.OpenRead(FullPath(name));
        return OperationalTemplateParser.Parse(stream);
    }

    public static OperationalTemplate ParseXml(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return OperationalTemplateParser.Parse(stream);
    }

    public static OperationalTemplateParseException ParseXmlFails(string xml)
    {
        return Should.Throw<OperationalTemplateParseException>(() => ParseXml(xml));
    }

    private static string[] Enumerate(string directory)
    {
        var full = Path.Combine(Root, directory);
        if (!Directory.Exists(full))
        {
            return [];
        }

        return Directory.EnumerateFiles(full, "*.opt", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
