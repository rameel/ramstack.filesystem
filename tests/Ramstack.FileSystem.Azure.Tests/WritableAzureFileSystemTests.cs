using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;

using Ramstack.FileSystem.Physical;
using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem.Azure;

[TestFixture]
[Category("Cloud:Azure")]
public class WritableAzureFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly HashSet<string> _list = [];
    private readonly TempFileStorage _storage = new();
    private readonly string _storageName = Guid.NewGuid().ToString("N");

    [OneTimeSetUp]
    public async Task Setup()
    {
        using var fs = GetFileSystem();

        await fs.CreateContainerAsync();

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

        foreach (var name in _list.ToArray())
        {
            using var fs = CreateFileSystem(name);

            try
            {
                await fs.DeleteDirectoryAsync("/");
            }
            catch (Exception exception)
            {
                Console.WriteLine(exception);
            }
        }
    }

    [Test]
    public async Task File_CopyTo_File_DifferentFileSystems()
    {
        using var fs1 = new PhysicalFileSystem(_storage.Root);
        using var fs2 = GetFileSystem();

        var source = fs1.GetFile("/0000.txt");
        var destination = fs2.GetFile("/0000.txt");

        var content = Guid.NewGuid().ToString();

        await using (var stream = await source.OpenWriteAsync())
        await using (var writer = new StreamWriter(stream))
            await writer.WriteAsync(content);

        Assert.That(await destination.ExistsAsync(), Is.False);

        await source.CopyToAsync(destination);
        Assert.That(await destination.ExistsAsync(), Is.True);

        using var reader = await destination.OpenTextAsync();
        Assert.That(
            await reader.ReadToEndAsync(),
            Is.EqualTo(content));
    }

    [Test]
    public async Task File_CopyTo_File_DifferentStorages()
    {
        using var fs1 = CreateFileSystem(Guid.NewGuid().ToString("N"));
        using var fs2 = GetFileSystem();

        await fs1.CreateContainerAsync();

        var source = fs1.GetFile("/1111.txt");
        var destination = fs2.GetFile("/1111.txt");

        var content = Guid.NewGuid().ToString();

        await using (var stream = await source.OpenWriteAsync())
        await using (var writer = new StreamWriter(stream))
            await writer.WriteAsync(content);

        Assert.That(await destination.ExistsAsync(), Is.False);

        await source.CopyToAsync(destination);
        Assert.That(await destination.ExistsAsync(), Is.True);

        using var reader = await destination.OpenTextAsync();
        Assert.That(
            await reader.ReadToEndAsync(),
            Is.EqualTo(content));
    }

    [Test]
    public async Task Directory_BatchDeleting()
    {
        // 1. Page size is a maximum of 5000 items.
        // 2. Each batch request supports a maximum of 256 sub-requests.
        //
        // We'll set it slightly higher to test pagination and batching functionality.
        const int Count = 5100;

        using var fs = GetFileSystem();
        for (var i = 0; i < Count; i++)
            await fs.WriteAsync($"/temp/{i:0000}", Stream.Null);

        Assert.That(
            await fs.GetFilesAsync("/temp").CountAsync(),
            Is.EqualTo(Count));

        await fs.DeleteDirectoryAsync("/temp");

        Assert.That(
            await fs.GetFilesAsync("/temp").AnyAsync(),
            Is.False);
    }

    [Test]
    public async Task CopyToAsync_ThroughSubFileSystem_CopiesOnServer()
    {
        var policy = new CopyCounterPolicy();
        using var fs = new SubFileSystem("/project", CreateFileSystem("127.0.0.1", _storageName, policy));

        var source = fs.GetFile("/README.md");
        var destination = fs.GetFile("/README - Sub copy.md");

        await source.CopyToAsync(destination);

        Assert.That(policy.Count, Is.EqualTo(1));
        Assert.That(await destination.ReadAllTextAsync(), Is.EqualTo(await source.ReadAllTextAsync()));
        await destination.DeleteAsync();
    }

    [Test]
    public async Task CopyToAsync_AnotherAccount_CopiesThroughClient()
    {
        // The account is identified by its address, so another host name stands for another account.
        var policy = new CopyCounterPolicy();
        using var fs1 = CreateFileSystem("127.0.0.1", _storageName, policy);
        using var fs2 = CreateFileSystem("localhost", _storageName, policy);

        var source = fs1.GetFile("/project/README.md");
        var destination = fs2.GetFile("/project/README - Account copy.md");

        await source.CopyToAsync(destination);

        Assert.That(policy.Count, Is.Zero);
        Assert.That(await destination.ReadAllTextAsync(), Is.EqualTo(await source.ReadAllTextAsync()));
        await destination.DeleteAsync();
    }

    [Test]
    public async Task CopyToAsync_SameFileThroughAnotherInstance_ThrowsAndKeepsContent([Values] bool overwrite)
    {
        using var fs1 = GetFileSystem();
        using var fs2 = new SubFileSystem("/project", GetFileSystem());

        var source = fs1.GetFile("/project/README.md");
        var content = await source.ReadAllTextAsync();

        Assert.That(content, Is.Not.Empty);
        Assert.That(
            async () => await source.CopyToAsync(fs2.GetFile("/README.md"), overwrite),
            Throws.TypeOf<IOException>().With.Message.Contains("to itself"));

        Assert.That(await source.ReadAllTextAsync(), Is.EqualTo(content));
    }

    [TestCase(null)]
    [TestCase("**")]
    public async Task GetFileNodesAsync_NamesWithTrailingSlash_ReturnsDirectories(string? pattern)
    {
        // By default, the client removes the trailing slash from the blob name.
        var options = new BlobClientOptions { TrimBlobNameSlashes = false };
        var container = new BlobContainerClient(GetConnectionString("127.0.0.1"), Guid.NewGuid().ToString("N"), options);

        using var fs = new AzureFileSystem(container);
        await fs.CreateContainerAsync();

        foreach (var name in new[] { "photos/", "photos/empty/", "photos/image.txt" })
            await container.UploadBlobAsync(name, Stream.Null);

        var directory = fs.GetDirectory("/photos");
        var nodes = pattern is null ? directory.GetFileNodesAsync() : directory.GetFileNodesAsync(pattern);
        var files = pattern is null ? directory.GetFilesAsync() : directory.GetFilesAsync(pattern);
        var directories = pattern is null ? directory.GetDirectoriesAsync() : directory.GetDirectoriesAsync(pattern);

        Assert.That(
            await nodes.Select(n => (n.FullName, n is VirtualDirectory)).ToArrayAsync(),
            Is.EquivalentTo([("/photos/empty", true), ("/photos/image.txt", false)]));

        Assert.That((await files.SingleAsync()).FullName, Is.EqualTo("/photos/image.txt"));
        Assert.That((await directories.SingleAsync()).FullName, Is.EqualTo("/photos/empty"));

        await container.DeleteAsync();
    }

    [Test]
    public void CopyToAsync_MissingDestinationContainer_ThrowsRequestFailedException()
    {
        using var fs1 = GetFileSystem();
        using var fs2 = CreateFileSystem(Guid.NewGuid().ToString("N"));

        // The source file exists, so the error must not be reported as a missing file,
        // although Azure returns the status code 404 in both cases.
        Assert.That(
            async () => await fs1.GetFile("/project/README.md").CopyToAsync(fs2.GetFile("/README.md")),
            Throws.TypeOf<RequestFailedException>().With.Property("ErrorCode").EqualTo("ContainerNotFound"));
    }

    protected override AzureFileSystem GetFileSystem() =>
        CreateFileSystem(_storageName);

    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);

    private AzureFileSystem CreateFileSystem(string storageName) =>
        CreateFileSystem("127.0.0.1", storageName);

    private AzureFileSystem CreateFileSystem(string host, string storageName, HttpPipelinePolicy? policy = null)
    {
        _list.Add(storageName);

        var options = new BlobClientOptions();
        if (policy is not null)
            options.AddPolicy(policy, HttpPipelinePosition.PerCall);

        return new AzureFileSystem(GetConnectionString(host), storageName, options)
        {
            IsReadOnly = false
        };
    }

    private static string GetConnectionString(string host) =>
        $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://{host}:10000/devstoreaccount1;";

    #region Inner type: CopyCounterPolicy

    /// <summary>
    /// Represents a policy that counts the copy operations performed by the server.
    /// </summary>
    private sealed class CopyCounterPolicy : HttpPipelineSynchronousPolicy
    {
        public int Count { get; private set; }

        public override void OnSendingRequest(HttpMessage message)
        {
            if (message.Request.Headers.Contains("x-ms-copy-source"))
                Count++;
        }
    }

    #endregion
}
