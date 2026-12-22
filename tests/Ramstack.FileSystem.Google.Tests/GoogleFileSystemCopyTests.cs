using Google.Cloud.Storage.V1;

namespace Ramstack.FileSystem.Google;

[TestFixture]
public class GoogleFileSystemCopyTests
{
    [Test]
    public void CopyToAsync_SameFileThroughAnotherInstance_ThrowsIOException([Values] bool overwrite)
    {
        // The copy operation is rejected before any request, so neither credentials nor a server are required.
        using var fs1 = new GoogleFileSystem(StorageClient.CreateUnauthenticated(), "bucket");
        using var fs2 = new GoogleFileSystem(StorageClient.CreateUnauthenticated(), "bucket");

        Assert.That(
            async () => await fs1.GetFile("/file.txt").CopyToAsync(fs2.GetFile("/file.txt"), overwrite),
            Throws.TypeOf<IOException>().With.Message.Contains("to itself"));
    }
}
