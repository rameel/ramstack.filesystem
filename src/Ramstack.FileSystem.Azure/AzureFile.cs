using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Ramstack.FileSystem.Azure;

/// <summary>
/// Represents an implementation of <see cref="VirtualFile"/> that maps a file to an Azure Storage blob.
/// </summary>
internal sealed class AzureFile : VirtualFile
{
    private readonly AzureFileSystem _fs;
    private BlobClient? _client;

    /// <inheritdoc />
    public override IVirtualFileSystem FileSystem => _fs;

    /// <summary>
    /// Initializes a new instance of the <see cref="AzureFile"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path to the file.</param>
    public AzureFile(AzureFileSystem fileSystem, string path) : base(path) =>
        _fs = fileSystem;

    /// <summary>
    /// Initializes a new instance of the <see cref="AzureFile"/> class.
    /// </summary>
    /// <param name="fileSystem">The file system associated with this file.</param>
    /// <param name="path">The path to the file.</param>
    /// <param name="properties">The properties of the file, if available.</param>
    public AzureFile(AzureFileSystem fileSystem, string path, VirtualNodeProperties? properties) : base(path, properties) =>
        _fs = fileSystem;

    /// <inheritdoc />
    protected override async ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            BlobProperties info = await GetBlobClient()
                .GetPropertiesAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return VirtualNodeProperties.CreateFileProperties(
                creationTime: info.CreatedOn,
                lastAccessTime: info.LastAccessed,
                lastWriteTime: info.LastModified,
                length: info.ContentLength);
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    protected override async ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await GetBlobClient()
                .OpenReadAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException e) when (e.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
    }

    /// <inheritdoc />
    protected override ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken)
    {
        var task = GetBlobClient().OpenWriteAsync(overwrite: true, cancellationToken: cancellationToken);
        return new ValueTask<Stream>(task);
    }

    /// <inheritdoc />
    protected override async ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
    {
        var options = new BlobUploadOptions();

        if (!overwrite)
        {
            options.Conditions = new BlobRequestConditions
            {
                IfNoneMatch = new ETag("*")
            };
        }

        try
        {
            await GetBlobClient()
                .UploadAsync(stream, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException e) when (!overwrite && IsExistingBlob(e))
        {
            throw new IOException($"The file '{FullName}' already exists.", e);
        }
    }

    /// <inheritdoc />
    protected override ValueTask DeleteCoreAsync(CancellationToken cancellationToken)
    {
        var task = GetBlobClient().DeleteIfExistsAsync(
            DeleteSnapshotsOption.IncludeSnapshots,
            cancellationToken: cancellationToken);

        return new ValueTask(task);
    }

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken)
    {
        var destination = _fs.CreateBlobClient(destinationPath);
        return CopyBlobAsync(destination, destinationPath, overwrite, cancellationToken);
    }

    /// <inheritdoc />
    protected override ValueTask CopyToCoreAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
    {
        // Another account can read the source only if the URI contains a SAS token.
        if (destination is AzureFile file && (_fs.IsSameAccount(file._fs) || GetBlobClient().Uri.Query.Length != 0))
            return CopyBlobAsync(file.GetBlobClient(), file.FullName, overwrite, cancellationToken);

        return base.CopyToCoreAsync(destination, overwrite, cancellationToken);
    }

    /// <inheritdoc />
    protected override bool IsSameFile(VirtualFile other)
    {
        return other is AzureFile file
            && FullName == file.FullName
            && _fs.AzureClient.Name == file._fs.AzureClient.Name
            && _fs.IsSameAccount(file._fs);
    }

    /// <summary>
    /// Asynchronously copies the current blob to the specified destination.
    /// </summary>
    /// <param name="destination">The destination blob client.</param>
    /// <param name="destinationPath">The path of the destination file.</param>
    /// <param name="overwrite">A boolean value indicating whether to overwrite the destination blob if it already exists.</param>
    /// <param name="cancellationToken">An optional cancellation token to cancel the operation.</param>
    /// <returns>
    /// A <see cref="ValueTask"/> representing the asynchronous operation.
    /// </returns>
    private async ValueTask CopyBlobAsync(BlobClient destination, string destinationPath, bool overwrite, CancellationToken cancellationToken)
    {
        var conditions = !overwrite
            ? new BlobRequestConditions { IfNoneMatch = new ETag("*") }
            : null;

        CopyFromUriOperation operation;

        try
        {
            operation = await destination
                .StartCopyFromUriAsync(
                    GetBlobClient().Uri,
                    destinationConditions: conditions,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException e) when (IsMissingSource(e))
        {
            throw new FileNotFoundException($"Unable to find file '{FullName}'.", FullName, e);
        }
        catch (RequestFailedException e) when (!overwrite && IsExistingBlob(e))
        {
            throw new IOException($"The file '{destinationPath}' already exists.", e);
        }

        await operation
            .WaitForCompletionAsync(
                pollingInterval: TimeSpan.FromMilliseconds(100),
                cancellationToken)
            .ConfigureAwait(false);

        BlobProperties properties = await destination
            .GetPropertiesAsync(cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (properties.CopyStatus != CopyStatus.Success)
        {
            var message = $"Error while copying file. {properties.CopyStatus}: {properties.CopyStatusDescription}";
            throw new InvalidOperationException(message);
        }

        // If the source is in another account, its error is reported with a separate code and the original status.
        static bool IsMissingSource(RequestFailedException e) =>
            e.ErrorCode == BlobErrorCode.BlobNotFound || (e.Status == 404 && e.ErrorCode == BlobErrorCode.CannotVerifyCopySource);
    }

    /// <summary>
    /// Determines whether the specified exception, thrown by a request that must not overwrite a blob,
    /// reports that the blob already exists.
    /// </summary>
    /// <param name="exception">The exception to check.</param>
    /// <returns>
    /// <see langword="true"/> if the blob already exists; otherwise, <see langword="false"/>.
    /// </returns>
    private static bool IsExistingBlob(RequestFailedException exception)
    {
        return exception.ErrorCode == BlobErrorCode.BlobAlreadyExists
            || exception.ErrorCode == BlobErrorCode.ConditionNotMet
            || exception.ErrorCode == BlobErrorCode.TargetConditionNotMet;
    }

    /// <summary>
    /// Returns the <see cref="BlobClient"/> associated with this file.
    /// </summary>
    /// <returns>
    /// The <see cref="BlobClient"/> instance used to manage this blob.
    /// </returns>
    private BlobClient GetBlobClient() =>
        _client ??= _fs.CreateBlobClient(FullName);
}
