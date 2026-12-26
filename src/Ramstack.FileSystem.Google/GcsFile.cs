using System.Net;

using Google;
using Google.Cloud.Storage.V1;

namespace Ramstack.FileSystem.Google;

/// <summary>
/// Represents an implementation of <see cref="VirtualFile"/> that maps a file to a Google Cloud Storage object.
/// </summary>
internal sealed class GcsFile : VirtualFile
{
    private readonly GoogleFileSystem _fs;
    private string? _objectName;

    /// <inheritdoc />
    public override IVirtualFileSystem FileSystem => _fs;

    /// <summary>
    /// Initializes a new instance of the <see cref="GcsFile"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path to the file.</param>
    public GcsFile(GoogleFileSystem fileSystem, string path) : base(path) =>
        _fs = fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="GcsFile"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path to the file.</param>
    /// <param name="properties">The properties of the file, if available.</param>
    public GcsFile(GoogleFileSystem fileSystem, string path, VirtualNodeProperties? properties) : base(path, properties) =>
        _fs = fileSystem;

    /// <inheritdoc />
    protected override async ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var obj = await _fs.StorageClient
                .GetObjectAsync(_fs.BucketName, GetObjectName(), cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return VirtualNodeProperties.CreateFileProperties(
                creationTime: obj.TimeCreatedDateTimeOffset.GetValueOrDefault(),
                lastAccessTime: default,
                lastWriteTime: obj.UpdatedDateTimeOffset.GetValueOrDefault(),
                length: (long?)obj.Size ?? 0);
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken)
    {
        var stream = CreateTempFileStream();

        try
        {
            await _fs.StorageClient
                .DownloadObjectAsync(_fs.BucketName, GetObjectName(), stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            stream.Position = 0;
            return stream;
        }
        catch (Exception e)
        {
            await stream.DisposeAsync().ConfigureAwait(false);

            if (e is GoogleApiException { HttpStatusCode: HttpStatusCode.NotFound })
                throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);

            throw;
        }

        static FileStream CreateTempFileStream()
        {
            const int BufferSize = 4096;
            const FileOptions Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous;

            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            return new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, BufferSize, Options);
        }
    }

    /// <inheritdoc />
    protected override ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken) =>
        new ValueTask<Stream>(new GcsWriteStream(_fs, GetObjectName()));

    /// <inheritdoc />
    protected override async ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        var obj = new global::Google.Apis.Storage.v1.Data.Object
        {
            Bucket = _fs.BucketName,
            Name = GetObjectName()
        };

        var options = new UploadObjectOptions();
        if (!overwrite)
            options.IfGenerationMatch = 0;

        // The client always uploads a seekable stream from its start.
        if (stream.CanSeek && stream.Position != 0)
            stream = new OffsetStream(stream);

        try
        {
            await _fs.StorageClient
                .UploadObjectAsync(obj, stream, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GoogleApiException e) when (!overwrite && e.HttpStatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException($"The file '{FullName}' already exists.", e);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask DeleteCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _fs.StorageClient
                .DeleteObjectAsync(_fs.BucketName, GetObjectName(), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            // Object doesn't exist, which is fine for this operation
        }
    }

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken) =>
        CopyObjectAsync(_fs.BucketName, GetObjectName(), _fs.BucketName, destinationPath[1..], overwrite, cancellationToken);

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
    {
        if (destination is GcsFile file && _fs.IsSameServer(file._fs))
            return CopyObjectAsync(_fs.BucketName, GetObjectName(), file._fs.BucketName, file.GetObjectName(), overwrite, cancellationToken);

        return base.CopyToCoreAsync(destination, overwrite, cancellationToken);
    }

    /// <inheritdoc />
    protected override bool IsSameFile(VirtualFile other)
    {
        return other is GcsFile file
            && FullName == file.FullName
            && _fs.BucketName == file._fs.BucketName
            && _fs.IsSameServer(file._fs);
    }

    /// <summary>
    /// Returns the object name associated with this file.
    /// </summary>
    /// <returns>
    /// The object name used in Google Cloud Storage.
    /// </returns>
    internal string GetObjectName() =>
        _objectName ??= FullName[1..];

    /// <summary>
    /// Asynchronously copies a source object to the specified destination.
    /// </summary>
    /// <param name="sourceBucket">The name of the source GCS bucket.</param>
    /// <param name="sourceObjectName">The source object name.</param>
    /// <param name="destinationBucket">The name of the destination GCS bucket.</param>
    /// <param name="destinationObjectName">The destination object name.</param>
    /// <param name="overwrite">A boolean value indicating whether to overwrite the destination object if it already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    private async ValueTask CopyObjectAsync(string sourceBucket, string sourceObjectName, string destinationBucket, string destinationObjectName, bool overwrite, CancellationToken cancellationToken)
    {
        var options = new CopyObjectOptions();
        if (!overwrite)
            options.IfGenerationMatch = 0;

        try
        {
            await _fs.StorageClient
                .CopyObjectAsync(sourceBucket, sourceObjectName, destinationBucket, destinationObjectName, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GoogleApiException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            // The response is the same for a missing source object and a missing destination bucket.
            if (await GetPropertiesCoreAsync(cancellationToken).ConfigureAwait(false) is not null)
                throw;

            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
        catch (GoogleApiException e) when (!overwrite && e.HttpStatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException($"The file '/{destinationObjectName}' already exists.", e);
        }
    }
}
