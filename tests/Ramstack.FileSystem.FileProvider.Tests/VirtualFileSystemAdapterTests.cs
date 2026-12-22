using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;

using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;

namespace Ramstack.FileSystem.Adapters;

[TestFixture]
public class VirtualFileSystemAdapterTests : VirtualFileSystemSpecificationTests
{
    private readonly TempFileStorage _storage = new TempFileStorage();

    [Test]
    public async Task GetPropertiesAsync_RefreshTrue_ReturnsCurrentState()
    {
        using var fs = GetFileSystem();

        var path = Path.Join(_storage.Root, "refresh");
        Directory.CreateDirectory(path);
        await File.WriteAllTextAsync(Path.Join(path, "file.txt"), "content");

        var file = fs.GetFile("/refresh/file.txt");
        var directory = fs.GetDirectory("/refresh");
        Assert.That((await file.GetPropertiesAsync()).Length, Is.EqualTo("content".Length));
        Assert.That((await directory.GetPropertiesAsync()).Exists, Is.True);

        await File.WriteAllTextAsync(Path.Join(path, "file.txt"), "new content");
        Assert.That((await file.GetPropertiesAsync(refresh: true)).Length, Is.EqualTo("new content".Length));

        Directory.Delete(path, recursive: true);
        Assert.That((await file.GetPropertiesAsync(refresh: true)).Exists, Is.False);
        Assert.That((await directory.GetPropertiesAsync(refresh: true)).Exists, Is.False);
    }

    [OneTimeTearDown]
    public void Cleanup() =>
        _storage.Dispose();

    /// <inheritdoc />
    protected override IVirtualFileSystem GetFileSystem() =>
        new VirtualFileSystemAdapter(new PhysicalFileProvider(_storage.Root, ExclusionFilters.None));

    /// <inheritdoc />
    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);
}
