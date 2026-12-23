using System.Net;
using System.Text;

using Google.Apis.Http;
using Google.Cloud.Storage.V1;

namespace Ramstack.FileSystem.Google;

[TestFixture]
public class GoogleFileSystemWriteTests
{
    [Test]
    public async Task WriteAsync_PartiallyReadStream_UploadsRemainder()
    {
        using var handler = new UploadHandler();

        var client = new StorageClientBuilder
        {
            UnauthenticatedAccess = true,
            HttpClientFactory = new StubHttpClientFactory(handler)
        };

        using var fs = new GoogleFileSystem(await client.BuildAsync(), "bucket");

        var stream = new MemoryStream("Hello, World!"u8.ToArray());
        stream.Position = 7;

        await fs.WriteAsync("/file.txt", stream);

        // The server accepted only two bytes of the first request, so the client sent the rest again.
        Assert.That(handler.Uploads, Has.Count.EqualTo(2));
        Assert.That(handler.Uploads[0], Is.EqualTo("bytes 0-5/6: World!"));
        Assert.That(handler.Uploads[1], Is.EqualTo("bytes 2-5/6: rld!"));
        Assert.That(stream.CanRead, Is.True);
    }

    #region Inner type: StubHttpClientFactory

    /// <summary>
    /// Represents a factory that creates HTTP clients with the specified handler.
    /// </summary>
    /// <param name="handler">The handler that processes the requests.</param>
    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) =>
            handler;
    }

    #endregion

    #region Inner type: UploadHandler

    /// <summary>
    /// Represents a handler that records the uploaded content and accepts only a part of the first request.
    /// </summary>
    private sealed class UploadHandler : HttpMessageHandler
    {
        public List<string> Uploads { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                var session = new HttpResponseMessage(HttpStatusCode.OK);
                session.Headers.Location = new Uri("http://localhost/session");
                return session;
            }

            var content = await request.Content!.ReadAsStringAsync(cancellationToken);
            Uploads.Add($"{request.Content.Headers.ContentRange}: {content}");

            if (Uploads.Count == 1)
            {
                var partial = new HttpResponseMessage(HttpStatusCode.PermanentRedirect);
                partial.Headers.TryAddWithoutValidation("Range", "bytes=0-1");
                return partial;
            }

            // The client compares the checksum with the one calculated from the stream.
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "crc32c": "6G1AGw==" }""", Encoding.UTF8, "application/json")
            };
        }
    }

    #endregion
}
