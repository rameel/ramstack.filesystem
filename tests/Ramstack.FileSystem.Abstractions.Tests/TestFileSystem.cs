using System.Text;

using Ramstack.FileSystem.Null;

namespace Ramstack.FileSystem;

/// <summary>
/// Represents an in-memory file system that records the copy operations it performs.
/// </summary>
internal sealed class TestFileSystem : IVirtualFileSystem
{
    private readonly Dictionary<string, string> _files;

    /// <summary>
    /// Gets the performed copy operations.
    /// </summary>
    public List<string> Copies { get; } = [];

    /// <inheritdoc />
    public bool IsReadOnly { get; init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="TestFileSystem"/> class.
    /// </summary>
    /// <param name="files">The files of the file system. Instances that share the files represent the same storage.</param>
    public TestFileSystem(Dictionary<string, string> files) =>
        _files = files;

    /// <inheritdoc />
    public VirtualFile GetFile(string path) =>
        new TestFile(this, VirtualPath.Normalize(path));

    /// <inheritdoc />
    public VirtualDirectory GetDirectory(string path) =>
        new NotFoundDirectory(this, path);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    #region Inner type: TestFile

    private sealed class TestFile : VirtualFile
    {
        private readonly TestFileSystem _fs;

        public override IVirtualFileSystem FileSystem => _fs;

        public TestFile(TestFileSystem fileSystem, string path) : base(path) =>
            _fs = fileSystem;

        protected override ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
        {
            var properties = _fs._files.TryGetValue(FullName, out var content)
                ? VirtualNodeProperties.CreateFileProperties(default, default, default, content.Length)
                : null;

            return new ValueTask<VirtualNodeProperties?>(properties);
        }

        protected override ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken) =>
            new ValueTask<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(_fs._files[FullName])));

        protected override ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        protected override async ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken)
        {
            using var content = new MemoryStream();
            await stream.CopyToAsync(content, cancellationToken);

            _fs._files[FullName] = Encoding.UTF8.GetString(content.ToArray());
        }

        protected override ValueTask DeleteCoreAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        protected override ValueTask CopyToCoreAsync(string destinationPath, bool overwrite, CancellationToken cancellationToken)
        {
            _fs.Copies.Add($"{FullName} -> {destinationPath}, overwrite: {overwrite}");
            _fs._files[destinationPath] = _fs._files[FullName];
            return default;
        }

        protected override ValueTask CopyToCoreAsync(VirtualFile destination, bool overwrite, CancellationToken cancellationToken)
        {
            _fs.Copies.Add($"{FullName} -> {destination.GetType().Name}:{destination.FullName}, overwrite: {overwrite}");
            return base.CopyToCoreAsync(destination, overwrite, cancellationToken);
        }

        protected override bool IsSameFile(VirtualFile other) =>
            other is TestFile file && FullName == file.FullName && _fs._files == file._fs._files;
    }

    #endregion
}
