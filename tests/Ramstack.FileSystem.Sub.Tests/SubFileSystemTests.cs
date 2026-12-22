using Ramstack.FileSystem.Physical;
using Ramstack.FileSystem.Prefixed;
using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;

namespace Ramstack.FileSystem.Sub;

[TestFixture]
public class SubFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly TempFileStorage _storage = new TempFileStorage();

    [Test]
    public async Task GetFileNodesAsync_RootPathWithPattern_ReturnsUnderlyingPaths()
    {
        using var inner = new PhysicalFileSystem(_storage.Root);
        using var fs = new SubFileSystem("/", inner);

        var expected = await inner.GetFileNodesAsync("/", "**").Select(node => node.FullName).ToListAsync();
        var actual = await fs.GetFileNodesAsync("/", "**").Select(node => node.FullName).ToListAsync();

        Assert.That(actual, Is.Not.Empty);
        Assert.That(actual, Is.EquivalentTo(expected));
    }

    [OneTimeTearDown]
    public void Cleanup() =>
        _storage.Dispose();

    protected override IVirtualFileSystem GetFileSystem() =>
        new SubFileSystem("/bin/app",
            new PrefixedFileSystem("/bin/app",
                new PhysicalFileSystem(_storage.Root)));

    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);
}
