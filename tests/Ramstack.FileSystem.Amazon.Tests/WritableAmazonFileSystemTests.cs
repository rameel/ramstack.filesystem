using System.Net;
using System.Reflection;

using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

using Ramstack.FileSystem.Physical;
using Ramstack.FileSystem.Specification.Tests;
using Ramstack.FileSystem.Specification.Tests.Utilities;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem.Amazon;

[TestFixture]
[Category("Cloud:Amazon")]
public class WritableAmazonFileSystemTests : VirtualFileSystemSpecificationTests
{
    private readonly HashSet<string> _buckets = [];
    private readonly TempFileStorage _storage = new TempFileStorage();
    private readonly string _storageName = Guid.NewGuid().ToString("N");

    [OneTimeSetUp]
    public async Task Setup()
    {
        using var fs = GetFileSystem();
        await fs.CreateBucketAsync();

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

        foreach (var name in _buckets.ToArray())
        {
            using var fs = CreateFileSystem(name);

            try
            {
                await fs.DeleteDirectoryAsync("/");
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
            }
        }
    }

    [Test]
    public async Task File_OpenWrite_InternalBufferWriteError_DoesNotCreateFile()
    {
        using var fs = GetFileSystem();

        await using (var stream = await fs.OpenWriteAsync("/error.log"))
        {
            var underlying = (FileStream)stream.GetType().GetField("_stream", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stream)!;
            Assert.That(underlying, Is.Not.Null);

            // Write enough data to trigger automatic part upload (>= 5 MiB).
            await stream.WriteAsync(new byte[6 * 1024 * 1024]);

            // Simulates an internal buffer write error.
            await underlying.DisposeAsync();

            try
            {
                await stream.WriteAsync(new byte[1024]);
                Assert.Fail();
            }
            catch
            {
                // Ignore
            }
        }

        Assert.That(
            await fs.FileExistsAsync("/error.log"),
            Is.False);
    }

    [Test]
    public async Task File_WriteHugeFile()
    {
        const int TotalLines = 500;

        using var fs = GetFileSystem();

        var value = new string('a', 100 * 1024);

        {
            await using var stream = await fs.OpenWriteAsync("/test.txt");
            await using var writer = new StreamWriter(stream);

            for (var i = 0; i < TotalLines; i++)
                await writer.WriteLineAsync(value);
        }

        {
            var file = fs.GetFile("/test.txt");

            Assert.That(
                await file.ExistsAsync(),
                Is.True);

            Assert.That(
                await file.GetLengthAsync(),
                Is.EqualTo(TotalLines * value.Length + TotalLines * Environment.NewLine.Length));

            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream);

            var count = 0;

            while (await reader.ReadLineAsync() is { } line)
            {
                Assert.That(line, Is.EqualTo(value));

                count++;
            }

            Assert.That(count, Is.EqualTo(TotalLines));

            await file.DeleteAsync();

            Assert.That(
                await file.ExistsAsync(),
                Is.False);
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

        await source.DeleteAsync();
        await destination.DeleteAsync();
    }

    [Test]
    public async Task File_CopyTo_File_DifferentStorages()
    {
        using var fs1 = CreateFileSystem(Guid.NewGuid().ToString("N"));
        using var fs2 = GetFileSystem();

        await fs1.CreateBucketAsync();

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

        await source.DeleteAsync();
        await destination.DeleteAsync();
    }

    [Test]
    public async Task File_OpenWrite_FlushDoesNotCauseUndersizedParts()
    {
        using var fs = GetFileSystem();

        const string Content = "Hello, World!";

        {
            await using var stream = await fs.OpenWriteAsync("/flush-test.txt");
            await using var writer = new StreamWriter(stream);

            // Write small data and flush multiple times.
            // Flush should be a no-op and not upload undersized parts.
            foreach (var ch in Content)
            {
                await writer.WriteAsync(ch);
                await writer.FlushAsync();
            }
        }
        {
            // ReSharper disable once UseAwaitUsing
            using var stream = await fs.OpenReadAsync("/flush-test.txt");
            using var reader = new StreamReader(stream);

            Assert.That(await reader.ReadToEndAsync(), Is.EqualTo(Content));
        }

        await fs.DeleteFileAsync("/flush-test.txt");
    }

    [Test]
    public async Task File_OpenWrite_FlushWithMultipartUpload()
    {
        using var fs = GetFileSystem();

        const int Count = 5;
        const string FileName = "/flush-multipart-test.bin";

        var chunk = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(chunk);

        {
            await using var stream = await fs.OpenWriteAsync(FileName);
            for (var i = 0; i < Count; i++)
                await stream.WriteAsync(chunk);
        }
        {
            var file = fs.GetFile(FileName);

            Assert.That(await file.ExistsAsync(), Is.True);
            Assert.That(await file.GetLengthAsync(), Is.EqualTo(chunk.Length * Count));

            // ReSharper disable once UseAwaitUsing
            using var stream = await file.OpenReadAsync();

            var bytes = new byte[chunk.Length];

            for (var i = 0; i < Count; i++)
            {
                var n = await ReadBlockAsync(stream, bytes);
                Assert.That(n, Is.EqualTo(bytes.Length));

                Assert.That(
                    bytes.AsSpan().SequenceEqual(chunk),
                    Is.True);
            }
        }

        await fs.DeleteFileAsync(FileName);

        static async Task<int> ReadBlockAsync(Stream stream, Memory<byte> memory)
        {
            var count = memory.Length;

            while (!memory.IsEmpty)
            {
                var n = await stream.ReadAsync(memory);
                if (n == 0)
                    return 0;

                memory = memory[n..];
            }

            return count;
        }
    }

    [Test]
    public async Task Directory_BatchDeleting()
    {
        // 1. The maximum list page size is 1000 items.
        // 2. The delete batch supports a maximum of 1000 keys.
        //
        // We'll set the count slightly higher to test pagination
        // and batching functionality.
        const int Count = 1100;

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

    [TestCase(null)]
    [TestCase("**")]
    public async Task GetFileNodesAsync_KeysWithTrailingSlash_ReturnsDirectories(string? pattern)
    {
        var storageName = Guid.NewGuid().ToString("N");

        using var fs = CreateFileSystem(storageName);
        using var client = CreateClient();

        await fs.CreateBucketAsync();

        foreach (var key in new[] { "photos/", "photos/empty/", "photos/image.txt" })
            await client.PutObjectAsync(new PutObjectRequest { BucketName = storageName, Key = key });

        var directory = fs.GetDirectory("/photos");
        var nodes = pattern is null ? directory.GetFileNodesAsync() : directory.GetFileNodesAsync(pattern);
        var files = pattern is null ? directory.GetFilesAsync() : directory.GetFilesAsync(pattern);
        var directories = pattern is null ? directory.GetDirectoriesAsync() : directory.GetDirectoriesAsync(pattern);

        Assert.That(
            await nodes.Select(n => (n.FullName, n is VirtualDirectory)).ToArrayAsync(),
            Is.EquivalentTo([("/photos/empty", true), ("/photos/image.txt", false)]));

        Assert.That((await files.SingleAsync()).FullName, Is.EqualTo("/photos/image.txt"));
        Assert.That((await directories.SingleAsync()).FullName, Is.EqualTo("/photos/empty"));
    }

    [TestCase(null)]
    [TestCase("**")]
    public void GetFileNodesAsync_CanceledBetweenPages_ThrowsOperationCanceledException(string? pattern)
    {
        using var fs = new AmazonS3FileSystem(new SingleKeyPageClient(), _storageName);
        var directory = fs.GetDirectory("/project");

        Assert.Multiple(() =>
        {
            AssertCanceled(token => pattern is null ? directory.GetFileNodesAsync(token) : directory.GetFileNodesAsync(pattern, token));
            AssertCanceled(token => pattern is null ? directory.GetFilesAsync(token) : directory.GetFilesAsync(pattern, token));
            AssertCanceled(token => pattern is null ? directory.GetDirectoriesAsync(token) : directory.GetDirectoriesAsync(pattern, token));
        });

        static void AssertCanceled(Func<CancellationToken, IAsyncEnumerable<VirtualNode>> enumerate)
        {
            Assert.That(async () =>
            {
                using var source = new CancellationTokenSource();

                await foreach (var _ in enumerate(source.Token))
                    source.Cancel();
            }, Throws.InstanceOf<OperationCanceledException>());
        }
    }

    [Test]
    public async Task DeleteAsync_CanceledBetweenPages_ThrowsOperationCanceledException()
    {
        using var source = new CancellationTokenSource();
        using var client = new SingleKeyPageClient();
        using var fs = new AmazonS3FileSystem(client, _storageName);

        await fs.WriteAsync("/canceled/1.txt", Stream.Null);
        await fs.WriteAsync("/canceled/2.txt", Stream.Null);

        client.ObjectsDeleted += source.Cancel;

        Assert.That(
            async () => await fs.DeleteDirectoryAsync("/canceled", source.Token),
            Throws.InstanceOf<OperationCanceledException>());

        Assert.That((await fs.GetFilesAsync("/canceled").SingleAsync()).Name, Is.EqualTo("2.txt"));

        await fs.DeleteDirectoryAsync("/canceled");
        Assert.That(await fs.GetFilesAsync("/canceled").AnyAsync(), Is.False);
    }

    [Test]
    public async Task CopyToAsync_ThroughSubFileSystem_CopiesContent()
    {
        using var fs = new SubFileSystem("/project", GetFileSystem());

        var source = fs.GetFile("/README.md");
        var destination = fs.GetFile("/README - Sub copy.md");

        await source.CopyToAsync(destination);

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

    [Test]
    public async Task CopyToAsync_AnotherServer_CopiesContent()
    {
        // The file system compares servers by URL, so another host name is treated as another server.
        using var fs1 = CreateFileSystem("127.0.0.1", _storageName);
        using var fs2 = GetFileSystem();

        var source = fs1.GetFile("/project/README.md");
        var destination = fs2.GetFile("/project/README - Another server.md");

        await source.CopyToAsync(destination);

        Assert.That(await destination.ReadAllTextAsync(), Is.EqualTo(await source.ReadAllTextAsync()));
        await destination.DeleteAsync();
    }

    [Test]
    public void CopyToAsync_ExistingFileWithoutOverwrite_ReportsDestination()
    {
        using var fs = GetFileSystem();

        Assert.That(
            async () => await fs.CopyFileAsync("/project/README.md", "/project/docs/user_manual.pdf"),
            Throws.TypeOf<IOException>().With.Message.Contains("'/project/docs/user_manual.pdf'"));
    }

    [Test]
    public async Task CopyToAsync_FileCreatedAfterExistenceCheck_ThrowsAndKeepsContent()
    {
        using var fs = new AmazonS3FileSystem(new MissingMetadataClient(), _storageName);

        await fs.WriteAsync("/temp/copy.txt", new MemoryStream("Hello"u8.ToArray()));

        Assert.That(
            async () => await fs.CopyFileAsync("/project/README.md", "/temp/copy.txt"),
            Throws.InstanceOf<IOException>().With.Message.Contains("'/temp/copy.txt' already exists"));

        Assert.That(await fs.ReadAllTextAsync("/temp/copy.txt"), Is.EqualTo("Hello"));

        await fs.DeleteFileAsync("/temp/copy.txt");
    }

    [Test]
    public void CopyToAsync_MissingDestinationBucket_ThrowsAmazonS3Exception()
    {
        using var fs1 = GetFileSystem();
        using var fs2 = CreateFileSystem(Guid.NewGuid().ToString("N"));

        // The source file exists, so the error must not be reported as a missing file,
        // although S3 returns the status code 404 in both cases.
        Assert.That(
            async () => await fs1.GetFile("/project/README.md").CopyToAsync(fs2.GetFile("/README.md")),
            Throws.TypeOf<AmazonS3Exception>().With.Property("ErrorCode").EqualTo("NoSuchBucket"));
    }

    protected override AmazonS3FileSystem GetFileSystem() =>
        CreateFileSystem(_storageName);

    protected override DirectoryInfo GetDirectoryInfo() =>
        new DirectoryInfo(_storage.Root);

    private AmazonS3FileSystem CreateFileSystem(string storageName) =>
        CreateFileSystem("localhost", storageName);

    private AmazonS3FileSystem CreateFileSystem(string host, string storageName)
    {
        _buckets.Add(storageName);

        return new AmazonS3FileSystem(CreateClient(host), bucketName: storageName);
    }

    private static AmazonS3Client CreateClient(string host = "localhost") =>
        new AmazonS3Client(CreateCredentials(), CreateConfig(host));

    private static BasicAWSCredentials CreateCredentials() =>
        new BasicAWSCredentials("rustfsadmin", "rustfsadmin");

    private static AmazonS3Config CreateConfig(string host)
    {
        return new AmazonS3Config
        {
            RegionEndpoint = RegionEndpoint.USEast1,
            ServiceURL = $"http://{host}:9000",
            ForcePathStyle = true
        };
    }

    #region Inner type: MissingMetadataClient

    /// <summary>
    /// Represents a client that reports every object as missing when its metadata is requested.
    /// </summary>
    private sealed class MissingMetadataClient() : AmazonS3Client(CreateCredentials(), CreateConfig("localhost"))
    {
        public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(string bucketName, string key, CancellationToken cancellationToken = default) =>
            throw new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound };
    }

    #endregion

    #region Inner type: SingleKeyPageClient

    /// <summary>
    /// Represents a client that lists objects in pages of a single key.
    /// </summary>
    private sealed class SingleKeyPageClient() : AmazonS3Client(CreateCredentials(), CreateConfig("localhost"))
    {
        /// <summary>
        /// Occurs after a batch of objects has been deleted.
        /// </summary>
        public event Action? ObjectsDeleted;

        public override Task<ListObjectsV2Response> ListObjectsV2Async(ListObjectsV2Request request, CancellationToken cancellationToken = default)
        {
            request.MaxKeys = 1;
            return base.ListObjectsV2Async(request, cancellationToken);
        }

        public override async Task<DeleteObjectsResponse> DeleteObjectsAsync(DeleteObjectsRequest request, CancellationToken cancellationToken = default)
        {
            var response = await base.DeleteObjectsAsync(request, cancellationToken);
            ObjectsDeleted?.Invoke();
            return response;
        }
    }

    #endregion
}
