using System.Net;
using System.Text;

using Google;
using Google.Apis.Download;
using Google.Cloud.Storage.V1;

using Object = Google.Apis.Storage.v1.Data.Object;

namespace Ramstack.FileSystem.Google;

[TestFixture]
public class GoogleFileSystemExceptionTests
{
    [Test]
    public void OpenReadAsync_MissingObject_ThrowsFileNotFoundException()
    {
        using var fs = CreateFileSystem(_ => HttpStatusCode.NotFound);

        Assert.That(
            async () => await fs.OpenReadAsync("/file.txt"),
            Throws.TypeOf<FileNotFoundException>().With.InnerException.TypeOf<GoogleApiException>());
    }

    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.Forbidden)]
    public void OpenReadAsync_FailedDownload_ClosesTemporaryFile(HttpStatusCode statusCode)
    {
        var client = new FailingStorageClient(statusCode);
        using var fs = new GoogleFileSystem(client, "bucket");

        Assert.That(async () => await fs.OpenReadAsync("/file.txt"), Throws.Exception);
        Assert.That(client.Destination, Is.Not.Null);
        Assert.That(client.Destination!.CanWrite, Is.False);
    }

    [Test]
    public void WriteAsync_ExistingObjectWithoutOverwrite_ThrowsIOException()
    {
        using var fs = CreateFileSystem(_ => HttpStatusCode.PreconditionFailed);

        Assert.That(
            async () => await fs.WriteAsync("/file.txt", Stream.Null),
            Throws.TypeOf<IOException>().With.Message.Contains("'/file.txt' already exists"));
    }

    [Test]
    public void CopyToAsync_ExistingObjectWithoutOverwrite_ThrowsIOException()
    {
        using var fs = CreateFileSystem(_ => HttpStatusCode.PreconditionFailed);

        Assert.That(
            async () => await fs.CopyFileAsync("/file.txt", "/copy.txt"),
            Throws.TypeOf<IOException>().With.Message.Contains("'/copy.txt' already exists"));
    }

    [Test]
    public void CopyToAsync_MissingObject_ThrowsFileNotFoundException()
    {
        using var fs = CreateFileSystem(_ => HttpStatusCode.NotFound);

        Assert.That(
            async () => await fs.CopyFileAsync("/file.txt", "/copy.txt"),
            Throws.TypeOf<FileNotFoundException>().With.Property("FileName").EqualTo("/file.txt"));
    }

    [Test]
    public void CopyToAsync_MissingDestinationBucket_ThrowsGoogleApiException()
    {
        // The copy request fails, but the metadata of the source object is available.
        using var fs = CreateFileSystem(method => method == HttpMethod.Get ? HttpStatusCode.OK : HttpStatusCode.NotFound);

        Assert.That(
            async () => await fs.CopyFileAsync("/file.txt", "/copy.txt"),
            Throws.TypeOf<GoogleApiException>());
    }

    private static GoogleFileSystem CreateFileSystem(Func<HttpMethod, HttpStatusCode> getStatusCode)
    {
        var client = new StorageClientBuilder
        {
            UnauthenticatedAccess = true,
            HttpClientFactory = new StubHttpClientFactory(new StatusHandler(getStatusCode))
        };

        return new GoogleFileSystem(client.Build(), "bucket");
    }

    #region Inner type: StatusHandler

    /// <summary>
    /// Represents a handler that responds with an empty object and the status code selected by the request method.
    /// </summary>
    /// <param name="getStatusCode">The function that returns the status code for the request method.</param>
    private sealed class StatusHandler(Func<HttpMethod, HttpStatusCode> getStatusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(getStatusCode(request.Method))
            {
                RequestMessage = request,
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };

            return Task.FromResult(response);
        }
    }

    #endregion

    #region Inner type: FailingStorageClient

    /// <summary>
    /// Represents a storage client that fails every download and keeps the stream it had to write to.
    /// </summary>
    /// <param name="statusCode">The status code of the error.</param>
    private sealed class FailingStorageClient(HttpStatusCode statusCode) : StorageClient
    {
        public Stream? Destination { get; private set; }

        public override Task<Object> DownloadObjectAsync(
            string bucket,
            string objectName,
            Stream destination,
            DownloadObjectOptions? options = null,
            CancellationToken cancellationToken = default,
            IProgress<IDownloadProgress>? progress = null)
        {
            Destination = destination;
            throw new GoogleApiException("storage") { HttpStatusCode = statusCode };
        }
    }

    #endregion
}
