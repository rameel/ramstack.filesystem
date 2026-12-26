using Google.Apis.Http;

namespace Ramstack.FileSystem.Google;

/// <summary>
/// Represents a factory that creates HTTP clients with the specified handler.
/// </summary>
/// <param name="handler">The handler that processes the requests.</param>
internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
{
    protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) =>
        handler;
}
