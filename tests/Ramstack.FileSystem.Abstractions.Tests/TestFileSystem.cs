using System.Runtime.CompilerServices;
using System.Text;

namespace Ramstack.FileSystem;

/// <summary>
/// Represents an in-memory file system that records the copy operations and counts the requests for properties.
/// </summary>
internal sealed class TestFileSystem : IVirtualFileSystem
{
    private readonly Dictionary<string, string> _files;

    /// <summary>
    /// Gets the performed copy operations.
    /// </summary>
    public List<string> Copies { get; } = [];

    /// <summary>
    /// Gets the number of requests for the properties of files and directories.
    /// </summary>
    public int PropertyRequests { get; private set; }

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
        new TestFile(this, VirtualPath.Normalize(path), properties: null);

    /// <inheritdoc />
    public VirtualDirectory GetDirectory(string path) =>
        new TestDirectory(this, VirtualPath.Normalize(path), properties: null);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private VirtualNodeProperties? GetFileProperties(string path)
    {
        return _files.TryGetValue(path, out var content)
            ? VirtualNodeProperties.CreateFileProperties(default, default, default, content.Length)
            : null;
    }

    #region Inner type: TestDirectory

    private sealed class TestDirectory : VirtualDirectory
    {
        private readonly TestFileSystem _fs;

        public override IVirtualFileSystem FileSystem => _fs;

        public TestDirectory(TestFileSystem fileSystem, string path, VirtualNodeProperties? properties) : base(path, properties) =>
            _fs = fileSystem;

        protected override ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
        {
            _fs.PropertyRequests++;

            var exists = _fs._files.Keys.Any(path => path.StartsWith(FullName + "/", StringComparison.Ordinal));
            return new ValueTask<VirtualNodeProperties?>(exists ? VirtualNodeProperties.None : null);
        }

        protected override ValueTask CreateCoreAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        protected override ValueTask DeleteCoreAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        protected override async IAsyncEnumerable<VirtualNode> GetFileNodesCoreAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;

            // As in a real storage, the listed nodes already have their properties.
            foreach (var path in _fs._files.Keys)
            {
                var directory = VirtualPath.GetDirectoryName(path);
                if (directory == FullName)
                    yield return new TestFile(_fs, path, _fs.GetFileProperties(path));
                else if (VirtualPath.GetDirectoryName(directory) == FullName)
                    yield return new TestDirectory(_fs, directory, VirtualNodeProperties.None);
            }
        }
    }

    #endregion

    #region Inner type: TestFile

    private sealed class TestFile : VirtualFile
    {
        private readonly TestFileSystem _fs;

        public override IVirtualFileSystem FileSystem => _fs;

        public TestFile(TestFileSystem fileSystem, string path, VirtualNodeProperties? properties) : base(path, properties) =>
            _fs = fileSystem;

        protected override ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken)
        {
            _fs.PropertyRequests++;
            return new ValueTask<VirtualNodeProperties?>(_fs.GetFileProperties(FullName));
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
