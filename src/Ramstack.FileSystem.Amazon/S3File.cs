using System.Net;

using Amazon.S3;
using Amazon.S3.Model;

namespace Ramstack.FileSystem.Amazon;

/// <summary>
/// Represents an implementation of <see cref="VirtualFile"/> that maps a file to an object in Amazon S3.
/// </summary>
internal sealed class S3File : VirtualFile
{
    private readonly AmazonS3FileSystem _fs;
    private readonly string _key;

    /// <inheritdoc />
    public override IVirtualFileSystem FileSystem => _fs;

    /// <summary>
    /// Initializes a new instance of the <see cref="S3File"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path to the file.</param>
    public S3File(AmazonS3FileSystem fileSystem, string path) : base(path) =>
        (_fs, _key) = (fileSystem, path[1..]);

    /// <summary>
    /// Initializes a new instance of the <see cref="VirtualFile"/> class with the specified path and properties.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The full path of the file.</param>
    /// <param name="properties">The properties of the file.</param>
    public S3File(AmazonS3FileSystem fileSystem, string path, VirtualNodeProperties? properties) : base(path, properties) =>
        (_fs, _key) = (fileSystem, path[1..]);

    /// <inheritdoc />
    protected override async ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await _fs.AmazonClient
                .GetObjectMetadataAsync(
                    new GetObjectMetadataRequest { BucketName = _fs.BucketName, Key = _key },
                    cancellationToken)
                .ConfigureAwait(false);

            return VirtualNodeProperties.CreateFileProperties(
                creationTime: default,
                lastAccessTime: default,
                lastWriteTime: metadata.LastModified.GetValueOrDefault(),
                length: metadata.ContentLength);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var response = await _fs.AmazonClient
                .GetObjectAsync(
                    new GetObjectRequest { BucketName = _fs.BucketName, Key = _key },
                    cancellationToken)
                .ConfigureAwait(false);

            return response.ResponseStream;
        }
        catch (AmazonS3Exception e) when (IsMissingObject(e))
        {
            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken)
    {
        var response = await _fs.AmazonClient
            .InitiateMultipartUploadAsync(_fs.BucketName, _key, cancellationToken)
            .ConfigureAwait(false);

        return new S3UploadStream(_fs.AmazonClient, _fs.BucketName, _key, response.UploadId);
    }

    /// <inheritdoc />
    protected override async ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        if (stream.CanSeek)
        {
            await PutObjectAsync(stream, overwrite, cancellationToken).ConfigureAwait(false);
            return;
        }

        // The SDK needs the content length before sending the request
        // and reads the content again when the request is retried.
        await using var buffer = CreateTempFileStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);

        buffer.Position = 0;
        await PutObjectAsync(buffer, overwrite, cancellationToken).ConfigureAwait(false);

        static FileStream CreateTempFileStream()
        {
            const int BufferSize = 4096;
            const FileOptions Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous;

            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize, Options);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask DeleteCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _fs.AmazonClient
                .DeleteObjectAsync(
                    new DeleteObjectRequest { BucketName = _fs.BucketName, Key = _key },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken) =>
        CopyObjectAsync(_fs.BucketName, _key, _fs.BucketName, destinationPath[1..], overwrite, cancellationToken);

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
    {
        if (destination is S3File file && _fs.IsSameServer(file._fs))
            return CopyObjectAsync(_fs.BucketName, _key, file._fs.BucketName, file._key, overwrite, cancellationToken);

        return base.CopyToCoreAsync(destination, overwrite, cancellationToken);
    }

    /// <inheritdoc />
    protected override bool IsSameFile(VirtualFile other)
    {
        return other is S3File file
            && _key == file._key
            && _fs.BucketName == file._fs.BucketName
            && _fs.IsSameServer(file._fs);
    }

    /// <summary>
    /// Asynchronously uploads the content of the stream, from its current position to the end, to the current object.
    /// </summary>
    /// <param name="stream">A seekable <see cref="Stream"/> containing the content to upload.</param>
    /// <param name="overwrite">A boolean value indicating whether to overwrite the object if it already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    private async ValueTask PutObjectAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        var request = new PutObjectRequest
        {
            BucketName = _fs.BucketName,
            Key = _key,
            InputStream = stream,
            AutoCloseStream = false,

            // Upload the rest of the stream instead of rewinding it to the start.
            // When a request is retried, the SDK returns to the original position.
            AutoResetStreamPosition = false
        };

        if (!overwrite)
            request.IfNoneMatch = "*";

        try
        {
            await _fs.AmazonClient
                .PutObjectAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AmazonS3Exception e) when (!overwrite && e.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException($"The file '{FullName}' already exists.", e);
        }
    }

    /// <summary>
    /// Asynchronously copies an object from the source bucket and key to the destination bucket and key.
    /// </summary>
    /// <param name="sourceBucket">The name of the source S3 bucket.</param>
    /// <param name="sourceKey">The key of the source object in the S3 bucket.</param>
    /// <param name="destinationBucket">The name of the destination S3 bucket.</param>
    /// <param name="destinationKey">The key of the destination object in the S3 bucket.</param>
    /// <param name="overwrite">A boolean value indicating whether to overwrite the destination object if it already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> that represents the asynchronous copy operation.
    /// </returns>
    private async ValueTask CopyObjectAsync(string sourceBucket, string sourceKey, string destinationBucket, string destinationKey, bool overwrite, CancellationToken cancellationToken)
    {
        // The copy request has the same condition, but some S3-compatible storages, such as MinIO,
        // ignore it and would silently overwrite the object, so its existence is checked in advance.
        if (!overwrite)
        {
            try
            {
                await _fs.AmazonClient
                    .GetObjectMetadataAsync(destinationBucket, destinationKey, cancellationToken)
                    .ConfigureAwait(false);

                throw new IOException($"The file '/{destinationKey}' already exists.");
            }
            catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
            }
        }

        var request = new CopyObjectRequest
        {
            SourceBucket = sourceBucket,
            SourceKey = sourceKey,
            DestinationBucket = destinationBucket,
            DestinationKey = destinationKey
        };

        if (!overwrite)
            request.IfNoneMatch = "*";

        try
        {
            await _fs.AmazonClient
                .CopyObjectAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AmazonS3Exception e) when (IsMissingObject(e))
        {
            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
        catch (AmazonS3Exception e) when (!overwrite && e.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException($"The file '/{destinationKey}' already exists.", e);
        }
    }

    /// <summary>
    /// Determines whether the specified exception reports that the requested object doesn't exist.
    /// </summary>
    /// <param name="exception">The exception to check.</param>
    /// <returns>
    /// <see langword="true"/> if the object doesn't exist; otherwise, <see langword="false"/>.
    /// </returns>
    private static bool IsMissingObject(AmazonS3Exception exception) =>
        // The status code is the same for a missing bucket.
        exception.ErrorCode == "NoSuchKey";
}
