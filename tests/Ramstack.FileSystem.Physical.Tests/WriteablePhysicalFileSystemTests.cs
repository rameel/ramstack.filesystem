using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;

namespace Ramstack.FileSystem.Physical;

[TestFixture]
public class WriteablePhysicalFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly TempFileStorage _storage = new TempFileStorage();

    [Test]
    public async Task Directory_GetProperties_ReturnsConsistentTimezones()
    {
        using var fs = GetFileSystem();

        var directory = await fs
            .GetDirectory("/project")
            .GetPropertiesAsync();

        Assert.That(
            directory.LastAccessTime.Offset,
            Is.EqualTo(directory.LastWriteTime.Offset));

        Assert.That(
            directory.CreationTime.Offset,
            Is.EqualTo(directory.LastWriteTime.Offset));
    }

    [Test]
    public async Task File_GetProperties_ReturnsConsistentTimezones()
    {
        using var fs = GetFileSystem();

        var file = await fs
            .GetFile("/project/docs/api_reference.md")
            .GetPropertiesAsync();

        Assert.That(
            file.LastAccessTime.Offset,
            Is.EqualTo(file.LastWriteTime.Offset));

        Assert.That(
            file.CreationTime.Offset,
            Is.EqualTo(file.LastWriteTime.Offset));
    }

    [Test]
    public async Task CopyToAsync_SameFileThroughAnotherRoot_ThrowsAndKeepsContent([Values] bool overwrite)
    {
        using var fs1 = GetFileSystem();
        using var fs2 = new PhysicalFileSystem(Path.Join(_storage.Root, "project") + Path.DirectorySeparatorChar);

        var source = fs1.GetFile("/project/README.md");
        var destination = fs2.GetFile("/README.md");
        var content = await source.ReadAllTextAsync();

        Assert.That(content, Is.Not.Empty);
        Assert.That(
            async () => await source.CopyToAsync(destination, overwrite),
            Throws.TypeOf<IOException>().With.Message.Contains("to itself"));

        Assert.That(await source.ReadAllTextAsync(), Is.EqualTo(content));
    }

    [Test]
    public async Task GetFileNodesAsync_CanceledDuringEnumeration_ThrowsOperationCanceledException([Values] bool cancelMethodToken)
    {
        using var fs = GetFileSystem();
        using var methodSource = new CancellationTokenSource();
        using var enumeratorSource = new CancellationTokenSource();

        await using var enumerator = fs
            .GetDirectory("/project")
            .GetFileNodesAsync(methodSource.Token)
            .GetAsyncEnumerator(enumeratorSource.Token);

        Assert.That(await enumerator.MoveNextAsync(), Is.True);

        (cancelMethodToken ? methodSource : enumeratorSource).Cancel();
        Assert.That(async () => await enumerator.MoveNextAsync(), Throws.InstanceOf<OperationCanceledException>());
    }

    [OneTimeTearDown]
    public void Cleanup() =>
        _storage.Dispose();

    /// <inheritdoc />
    protected override IVirtualFileSystem GetFileSystem() =>
        new PhysicalFileSystem(_storage.Root);

    /// <inheritdoc />
    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);
}
