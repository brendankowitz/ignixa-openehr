// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// <see cref="BootstrapOptFiles"/> strips exactly one leading UTF-8 byte order mark, as the Api's upload decoding
/// (<c>TemplateXmlEncoding</c>) does, so a file and the same bytes uploaded over HTTP are the same text.
/// <see cref="BootstrapOptFiles.IsLink"/> looks the entry's link metadata up afresh on every call: the check after an
/// OPT file is opened must see a link that replaced the file after the check before it. .NET caches
/// <see cref="FileSystemInfo.LinkTarget"/> (null included) on the instance, so a second read of it cannot. A replacement
/// between the two checks of a real read cannot be timed deterministically, and a file link needs a privilege on
/// Windows, so the entry here is a folder replaced by a junction (a symbolic link elsewhere), which needs none.
/// </summary>
public sealed class BootstrapOptFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ignixa-openehr-p22-" + Guid.NewGuid().ToString("N"));
    private readonly string _entry;
    private readonly string _target;

    public BootstrapOptFilesTests()
    {
        _entry = Path.Combine(_root, "entry");
        _target = Path.Combine(_root, "target");
        Directory.CreateDirectory(_entry);
        Directory.CreateDirectory(_target);
    }

    [Fact]
    public void GivenAnEntryCheckedThenReplacedByALink_WhenCheckedAgainThroughTheSameInstance_ThenItIsALink()
    {
        var entry = new DirectoryInfo(_entry);
        BootstrapOptFiles.IsLink(entry).ShouldBeFalse();
        Directory.Delete(_entry);
        FhirIntegrationHarness.CreateDirectoryLink(_entry, _target);

        bool isLink = BootstrapOptFiles.IsLink(entry);

        isLink.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, "<a/>")]
    [InlineData(1, "<a/>")]
    [InlineData(2, "\uFEFF<a/>")]
    [InlineData(3, "\uFEFF\uFEFF<a/>")]
    public async Task GivenAnOptFileAfterUtf8ByteOrderMarks_WhenRead_ThenExactlyOneMarkIsStrippedAsOnUpload(int marks, string expected)
    {
        string folder = Path.Combine(_root, "templates");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(
            Path.Combine(folder, "a.opt"),
            [.. Enumerable.Repeat<byte[]>([0xEF, 0xBB, 0xBF], marks).SelectMany(mark => mark), .. "<a/>"u8],
            CancellationToken.None);

        (IReadOnlyList<BootstrapOptFile> files, IReadOnlyList<string> failures) = await BootstrapOptFiles.ReadAsync(new DirectoryInfo(folder), CancellationToken.None);

        failures.ShouldBeEmpty();
        files.ShouldHaveSingleItem().ShouldBe(new BootstrapOptFile("templates/a.opt", expected));
    }

    public void Dispose()
    {
        // Removes a link alone, never what it points to, before the folder.
        if (new DirectoryInfo(_entry) is { Exists: true, LinkTarget: not null })
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.Delete(_entry);
            }
            else
            {
                File.Delete(_entry);
            }
        }

        Directory.Delete(_root, recursive: true);
    }
}
