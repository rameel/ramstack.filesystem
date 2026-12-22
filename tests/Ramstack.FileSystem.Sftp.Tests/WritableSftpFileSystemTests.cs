using System.Security.Cryptography;

using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem.Sftp;

[TestFixture]
[Category("Cloud:Sftp")]
public class WritableSftpFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly TempFileStorage _storage = new TempFileStorage();
    private readonly string _root = $"{SftpTestServer.Root}/{Guid.NewGuid():N}";

    [OneTimeSetUp]
    public async Task Setup()
    {
        using var fs = GetFileSystem();

        foreach (var path in Directory.EnumerateFiles(_storage.Root, "*", SearchOption.AllDirectories))
        {
            await using var stream = File.OpenRead(path);
            await fs.WriteAsync(path[_storage.Root.Length..], stream, overwrite: true);
        }
    }

    [OneTimeTearDown]
    public async Task Cleanup()
    {
        _storage.Dispose();

        using var fs = GetFileSystem();
        await fs.DeleteDirectoryAsync("/");
    }

    [Test]
    public async Task OpenWriteAsync_LargeContent_RoundTrips()
    {
        using var fs = GetFileSystem();

        var file = fs.GetFile("/large/open-write.bin");
        var data = RandomNumberGenerator.GetBytes(8 * 1024 * 1024 + 123);

        await using (var stream = await file.OpenWriteAsync())
        {
            // The chunk size is deliberately not a multiple of the transfer buffer size.
            for (var offset = 0; offset < data.Length; offset += 100_000)
                await stream.WriteAsync(data.AsMemory(offset, Math.Min(100_000, data.Length - offset)));
        }

        Assert.That(await file.GetLengthAsync(), Is.EqualTo(data.Length));
        Assert.That(await file.ReadAllBytesAsync(), Is.EqualTo(data));

        await fs.DeleteDirectoryAsync("/large");
    }

    [Test]
    public async Task WriteAsync_LargeContent_RoundTrips()
    {
        using var fs = GetFileSystem();

        var file = fs.GetFile("/large/write.bin");
        var data = RandomNumberGenerator.GetBytes(8 * 1024 * 1024 + 123);

        await file.WriteAsync(new MemoryStream(data));

        Assert.That(await file.GetLengthAsync(), Is.EqualTo(data.Length));
        Assert.That(await file.ReadAllBytesAsync(), Is.EqualTo(data));

        await fs.DeleteDirectoryAsync("/large");
    }

    [Test]
    public async Task GetPropertiesAsync_ExistingFile_ReturnsLengthAndLastWriteTime()
    {
        using var fs = GetFileSystem();

        var file = fs.GetFile("/properties.bin");
        await file.WriteAsync(new MemoryStream(new byte[1234]));

        var properties = await file.GetPropertiesAsync(refresh: true);

        Assert.That(properties.Exists, Is.True);
        Assert.That(properties.Length, Is.EqualTo(1234));
        Assert.That(properties.LastWriteTime, Is.EqualTo(DateTimeOffset.UtcNow).Within(TimeSpan.FromMinutes(5)));

        await file.DeleteAsync();
    }

    [Test]
    public async Task ExistsAsync_NodeOfOtherKind_ReturnsFalse()
    {
        using var fs = GetFileSystem();

        Assert.That(await fs.GetFile("/project/assets").ExistsAsync(), Is.False);
        Assert.That(await fs.GetDirectory("/project/README.md").ExistsAsync(), Is.False);
    }

    [Test]
    public async Task Operations_RunConcurrently_Succeed()
    {
        using var fs = GetFileSystem();

        var tasks = Enumerable
            .Range(0, 32)
            .Select(async i =>
            {
                // ReSharper disable once AccessToDisposedClosure
                var file = fs.GetFile($"/concurrent/{i % 4}/{i:00}.bin");
                var data = RandomNumberGenerator.GetBytes(200_000 + i);

                if (i % 2 == 0)
                {
                    await file.WriteAsync(new MemoryStream(data));
                }
                else
                {
                    await using var stream = await file.OpenWriteAsync();
                    await stream.WriteAsync(data);
                }

                Assert.That(await file.ReadAllBytesAsync(), Is.EqualTo(data));
                Assert.That(await file.Directory.GetFilesAsync().AnyAsync(f => f.FullName == file.FullName), Is.True);

                await file.DeleteAsync();
                Assert.That(await file.ExistsAsync(), Is.False);
            });

        await Task.WhenAll(tasks);
        await fs.DeleteDirectoryAsync("/concurrent");
    }

    [Test]
    public async Task Operations_ClientDisconnected_Reconnects()
    {
        var client = SftpTestServer.CreateClient();
        using var fs = new SftpFileSystem(client);

        var path = $"{_root}/project/README.md";

        Assert.That(await fs.FileExistsAsync(path), Is.True);
        Assert.That(client.IsConnected, Is.True);

        client.Disconnect();
        Assert.That(client.IsConnected, Is.False);

        Assert.That(await fs.FileExistsAsync(path), Is.True);
        Assert.That(client.IsConnected, Is.True);
    }

    [Test]
    public async Task GetFileNodesAsync_SymbolicLinks_ReturnsTargetKindAndProperties()
    {
        using var fs = GetFileSystem();

        await fs.WriteAsync("/links-target/data.bin", new MemoryStream(new byte[4321]));
        await fs.CreateDirectoryAsync("/links");

        using (var client = SftpTestServer.CreateClient())
        {
            await client.ConnectAsync(CancellationToken.None);

            client.SymbolicLink($"{_root}/links-target/data.bin", $"{_root}/links/file");
            client.SymbolicLink($"{_root}/links-target", $"{_root}/links/directory");
            client.SymbolicLink($"{_root}/links-target/missing", $"{_root}/links/broken");
        }

        var nodes = await fs
            .GetDirectory("/links")
            .GetFileNodesAsync()
            .ToDictionaryAsync(n => n.Name);

        Assert.That(nodes.Keys, Is.EquivalentTo(["file", "directory", "broken"]));

        Assert.That(nodes["file"], Is.InstanceOf<VirtualFile>());
        Assert.That(await ((VirtualFile)nodes["file"]).GetLengthAsync(), Is.EqualTo(4321));
        Assert.That(await fs.GetFile("/links/file").GetLengthAsync(), Is.EqualTo(4321));

        Assert.That(nodes["directory"], Is.InstanceOf<VirtualDirectory>());
        Assert.That(await nodes["directory"].ExistsAsync(), Is.True);
        Assert.That(
            await ((VirtualDirectory)nodes["directory"]).GetFilesAsync().Select(f => f.FullName).ToArrayAsync(),
            Is.EquivalentTo(["/links/directory/data.bin"]));

        Assert.That(nodes["broken"], Is.InstanceOf<VirtualFile>());
        Assert.That(await nodes["broken"].ExistsAsync(), Is.False);

        await fs.DeleteDirectoryAsync("/links");
        await fs.DeleteDirectoryAsync("/links-target");
    }

    [Test]
    public async Task DeleteAsync_DirectoryWithSymbolicLinks_KeepsLinkTargets()
    {
        using var fs = GetFileSystem();

        await fs.WriteAsync("/kept/data.bin", new MemoryStream(new byte[16]));
        await fs.WriteAsync("/kept/nested/data.bin", new MemoryStream(new byte[16]));
        await fs.WriteAsync("/deleted/nested/data.bin", new MemoryStream(new byte[16]));

        using (var client = SftpTestServer.CreateClient())
        {
            await client.ConnectAsync(CancellationToken.None);

            client.SymbolicLink($"{_root}/kept/data.bin", $"{_root}/deleted/file");
            client.SymbolicLink($"{_root}/kept/nested", $"{_root}/deleted/nested/directory");
        }

        await fs.DeleteDirectoryAsync("/deleted");

        Assert.That(await fs.DirectoryExistsAsync("/deleted"), Is.False);
        Assert.That(await fs.FileExistsAsync("/kept/data.bin"), Is.True);
        Assert.That(await fs.FileExistsAsync("/kept/nested/data.bin"), Is.True);

        await fs.DeleteDirectoryAsync("/kept");
    }

    [Test]
    public async Task DeleteAsync_DirectoryDeletedConcurrently_Succeeds()
    {
        using var fs = GetFileSystem();

        for (var i = 0; i < 20; i++)
        {
            await fs.WriteAsync($"/deleted-concurrently/{i:00}.bin", new MemoryStream(new byte[16]));
            await fs.WriteAsync($"/deleted-concurrently/nested/{i:00}.bin", new MemoryStream(new byte[16]));
        }

        // Every caller lists the same entries, so each entry is removed by one caller
        // and is already missing for the others.
        var tasks = Enumerable
            .Range(0, 4)
            .Select(_ =>
                // ReSharper disable once AccessToDisposedClosure
                fs.DeleteDirectoryAsync("/deleted-concurrently").AsTask());

        await Task.WhenAll(tasks);

        Assert.That(await fs.DirectoryExistsAsync("/deleted-concurrently"), Is.False);
    }

    protected override IVirtualFileSystem GetFileSystem() =>
        new SubFileSystem(_root, SftpTestServer.CreateFileSystem());

    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);
}
