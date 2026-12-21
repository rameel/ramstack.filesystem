using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem.Sftp;

[TestFixture]
[Category("Cloud:Sftp")]
public class ReadonlySftpFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly TempFileStorage _storage = new TempFileStorage();
    private readonly string _root = $"{SftpTestServer.Root}/{Guid.NewGuid():N}";

    [OneTimeSetUp]
    public async Task Setup()
    {
        using var fs = CreateFileSystem(isReadOnly: false);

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

        using var fs = CreateFileSystem(isReadOnly: false);
        await fs.DeleteDirectoryAsync("/");
    }

    protected override IVirtualFileSystem GetFileSystem() =>
        CreateFileSystem(isReadOnly: true);

    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);

    private SubFileSystem CreateFileSystem(bool isReadOnly) =>
        new SubFileSystem(_root, SftpTestServer.CreateFileSystem(isReadOnly));
}
