using Ramstack.FileSystem.Composite;
using Ramstack.FileSystem.Globbing;
using Ramstack.FileSystem.Prefixed;
using Ramstack.FileSystem.Readonly;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem;

[TestFixture]
public class VirtualFileCopyTests
{
    private Dictionary<string, string> _files = null!;
    private TestFileSystem _fs = null!;

    [SetUp]
    public void Setup()
    {
        _files = new Dictionary<string, string>
        {
            ["/dir/a.txt"] = "content",
            ["/dir/b.txt"] = "old"
        };
        _fs = new TestFileSystem(_files);
    }

    [TestCaseSource(nameof(GetWrappers))]
    public async Task CopyToAsync_WrappedSource_CopiedByProvider(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        await wrap(_fs, "/dir/a.txt").CopyToAsync(_fs.GetFile("/dir/b.txt"), overwrite: true);

        Assert.That(_fs.Copies.Single(), Is.EqualTo("/dir/a.txt -> /dir/b.txt, overwrite: True"));
        Assert.That(_files["/dir/b.txt"], Is.EqualTo("content"));
    }

    [TestCaseSource(nameof(GetWritableWrappers))]
    public async Task CopyToAsync_WrappedDestination_CopiedByProvider(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        await _fs.GetFile("/dir/a.txt").CopyToAsync(wrap(_fs, "/dir/c.txt"), overwrite: false);

        Assert.That(_fs.Copies.Single(), Is.EqualTo("/dir/a.txt -> /dir/c.txt, overwrite: False"));
        Assert.That(_files["/dir/c.txt"], Is.EqualTo("content"));
    }

    [TestCaseSource(nameof(GetWritableWrappers))]
    public async Task CopyToAsync_PathInWrapper_CopiedByProvider(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        var source = wrap(_fs, "/dir/a.txt");
        await source.CopyToAsync(source.DirectoryName + "/x/../c.txt");

        Assert.That(_fs.Copies.Single(), Is.EqualTo("/dir/a.txt -> /dir/c.txt, overwrite: False"));
        Assert.That(_files["/dir/c.txt"], Is.EqualTo("content"));
    }

    [Test]
    public async Task CopyToAsync_WrappedFilesOfDifferentProviders_PassesProviderFile()
    {
        var files = new Dictionary<string, string>();
        var source = new SubFileSystem("/dir", _fs).GetFile("/a.txt");
        var destination = new PrefixedFileSystem("/prefix", new TestFileSystem(files)).GetFile("/prefix/a.txt");

        await source.CopyToAsync(destination);

        Assert.That(_fs.Copies.Single(), Is.EqualTo("/dir/a.txt -> TestFile:/a.txt, overwrite: False"));
        Assert.That(files["/a.txt"], Is.EqualTo("content"));
    }

    [TestCaseSource(nameof(GetWrappers))]
    public void CopyToAsync_WrappedSourceIsDestination_ThrowsIOException(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        var source = wrap(_fs, "/dir/a.txt");
        AssertCopyToItselfThrows(() => source.CopyToAsync(_fs.GetFile("/dir/a.txt"), overwrite: true));
    }

    [TestCaseSource(nameof(GetWritableWrappers))]
    public void CopyToAsync_WrappedDestinationIsSource_ThrowsIOException(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        var destination = wrap(_fs, "/dir/a.txt");
        AssertCopyToItselfThrows(() => _fs.GetFile("/dir/a.txt").CopyToAsync(destination, overwrite: true));
    }

    [TestCaseSource(nameof(GetWritableWrappers))]
    public void CopyToAsync_OwnPathInWrapper_ThrowsIOException(Func<IVirtualFileSystem, string, VirtualFile> wrap)
    {
        var source = wrap(_fs, "/dir/a.txt");
        AssertCopyToItselfThrows(() => source.CopyToAsync(source.FullName, overwrite: true));
    }

    [Test]
    public void CopyToAsync_SameFileOfAnotherInstance_ThrowsIOException()
    {
        var destination = new TestFileSystem(_files).GetFile("/dir/a.txt");
        AssertCopyToItselfThrows(() => _fs.GetFile("/dir/a.txt").CopyToAsync(destination, overwrite: true));
    }

    [Test]
    public void CopyToAsync_ReadOnlyFileSystemWrappedAsWritable_ThrowsNotSupportedException()
    {
        var fs = new TestFileSystem(_files) { IsReadOnly = true };
        var destination = new WrapperFile(fs.GetFile("/dir/b.txt"), underlying: true);

        Assert.That(destination.IsReadOnly, Is.False);
        Assert.That(
            async () => await fs.GetFile("/dir/a.txt").CopyToAsync(destination, overwrite: true),
            Throws.TypeOf<NotSupportedException>());

        Assert.That(_files["/dir/b.txt"], Is.EqualTo("old"));
    }

    [Test]
    public void CopyToAsync_ReadOnlyLayerWrappedAsWritable_ThrowsNotSupportedException()
    {
        var destination = new WrapperFile(new ReadonlyFileSystem(_fs).GetFile("/dir/b.txt"), underlying: true);

        Assert.That(
            async () => await _fs.GetFile("/dir/a.txt").CopyToAsync(destination, overwrite: true),
            Throws.TypeOf<NotSupportedException>());

        Assert.That(_files["/dir/b.txt"], Is.EqualTo("old"));
    }

    [Test]
    public async Task GetUnderlyingFileAsync_NestedWrappers_ReturnsInnermostFile()
    {
        var file = new PrefixedFileSystem("/prefix", new SubFileSystem("/dir", _fs)).GetFile("/prefix/a.txt");
        var underlying = await new WrapperFile(file, underlying: true).GetInnermostFileAsync();

        Assert.That(underlying.FileSystem, Is.SameAs(_fs));
        Assert.That(underlying.FullName, Is.EqualTo("/dir/a.txt"));
    }

    [Test]
    public async Task GetUnderlyingFileAsync_NoUnderlyingFile_ReturnsItself()
    {
        var file = new WrapperFile(_fs.GetFile("/dir/a.txt"), underlying: false);
        Assert.That(await file.GetInnermostFileAsync(), Is.SameAs(file));
    }

    [Test]
    public async Task CopyToAsync_WrappedDestination_RefreshesUnderlyingFile()
    {
        var file = _fs.GetFile("/dir/c.txt");
        Assert.That((await file.GetPropertiesAsync()).Exists, Is.False);

        await _fs.GetFile("/dir/a.txt").CopyToAsync(new WrapperFile(file, underlying: true));

        Assert.That((await file.GetPropertiesAsync()).Exists, Is.True);
    }

    [Test]
    public async Task CopyToAsync_WrapperWithoutUnderlyingFile_CopiesContentOfWrapper()
    {
        var source = new WrapperFile(_fs.GetFile("/dir/a.txt"), underlying: false);
        await source.CopyToAsync(_fs.GetFile("/dir/b.txt"), overwrite: true);

        Assert.That(_fs.Copies, Is.Empty);
        Assert.That(_files["/dir/b.txt"], Is.EqualTo("wrapper"));
    }

    [Test]
    public void CopyToAsync_FileExcludedByGlobbing_ThrowsFileNotFoundException()
    {
        var source = new GlobbingFileSystem(_fs, "**/*.md").GetFile("/dir/a.txt");

        Assert.That(
            async () => await source.CopyToAsync(_fs.GetFile("/dir/b.txt"), overwrite: true),
            Throws.TypeOf<FileNotFoundException>());

        Assert.That(_files["/dir/b.txt"], Is.EqualTo("old"));
    }

    [Test]
    public void CopyToAsync_FileMissingInComposite_ThrowsFileNotFoundException()
    {
        var source = new CompositeFileSystem(_fs).GetFile("/dir/missing.txt");

        Assert.That(
            async () => await source.CopyToAsync(_fs.GetFile("/dir/b.txt"), overwrite: true),
            Throws.TypeOf<FileNotFoundException>());

        Assert.That(_files["/dir/b.txt"], Is.EqualTo("old"));
    }

    private void AssertCopyToItselfThrows(Func<ValueTask> copy)
    {
        Assert.That(
            async () => await copy(),
            Throws.TypeOf<IOException>().With.Message.Contains("to itself"));

        Assert.That(_fs.Copies, Is.Empty);
        Assert.That(_files["/dir/a.txt"], Is.EqualTo("content"));
    }

    private static IEnumerable<TestCaseData> GetWrappers()
    {
        foreach (var data in GetWritableWrappers())
            yield return data;

        yield return Create("Readonly", (fs, path) => new ReadonlyFileSystem(fs).GetFile(path));
        yield return Create("Globbing", (fs, path) => new GlobbingFileSystem(fs, "**/*.txt").GetFile(path));
        yield return Create("Composite", (fs, path) => new CompositeFileSystem(new TestFileSystem([]), fs).GetFile(path));
        yield return Create("Readonly(Composite(Sub))", (fs, path) =>
            new ReadonlyFileSystem(new CompositeFileSystem(new SubFileSystem("/", fs))).GetFile(path));
    }

    private static IEnumerable<TestCaseData> GetWritableWrappers()
    {
        yield return Create("Sub", (fs, path) => new SubFileSystem("/dir", fs).GetFile(path["/dir".Length..]));
        yield return Create("Prefixed", (fs, path) => new PrefixedFileSystem("/prefix", fs).GetFile("/prefix" + path));
        yield return Create("Prefixed(Sub)", (fs, path) =>
            new PrefixedFileSystem("/prefix", new SubFileSystem("/dir", fs)).GetFile("/prefix" + path["/dir".Length..]));
    }

    private static TestCaseData Create(string name, Func<IVirtualFileSystem, string, VirtualFile> wrap) =>
        new TestCaseData(wrap).SetArgDisplayNames(name);

    #region Inner type: WrapperFile

    private sealed class WrapperFile(VirtualFile file, bool underlying) : VirtualFile(file.FullName)
    {
        public override IVirtualFileSystem FileSystem { get; } = new TestFileSystem([]);

        public ValueTask<VirtualFile> GetInnermostFileAsync() =>
            GetUnderlyingFileAsync();

        protected override ValueTask<VirtualNodeProperties?> GetPropertiesCoreAsync(CancellationToken cancellationToken) =>
            file.GetPropertiesAsync(cancellationToken)!;

        protected override ValueTask<Stream> OpenReadCoreAsync(CancellationToken cancellationToken) =>
            new ValueTask<Stream>(new MemoryStream("wrapper"u8.ToArray()));

        protected override ValueTask<Stream> OpenWriteCoreAsync(CancellationToken cancellationToken) =>
            file.OpenWriteAsync(cancellationToken);

        protected override ValueTask WriteCoreAsync(Stream stream, bool overwrite, CancellationToken cancellationToken) =>
            file.WriteAsync(stream, overwrite, cancellationToken);

        protected override ValueTask DeleteCoreAsync(CancellationToken cancellationToken) =>
            file.DeleteAsync(cancellationToken);

        protected override ValueTask<VirtualFile?> GetUnderlyingFileCoreAsync(CancellationToken cancellationToken) =>
            new ValueTask<VirtualFile?>(underlying ? file : null);
    }

    #endregion
}
