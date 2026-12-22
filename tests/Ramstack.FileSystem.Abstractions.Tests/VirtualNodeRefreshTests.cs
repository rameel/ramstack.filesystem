using Ramstack.FileSystem.Composite;
using Ramstack.FileSystem.Globbing;
using Ramstack.FileSystem.Prefixed;
using Ramstack.FileSystem.Readonly;
using Ramstack.FileSystem.Sub;

namespace Ramstack.FileSystem;

[TestFixture]
public class VirtualNodeRefreshTests
{
    private Dictionary<string, string> _files = null!;
    private TestFileSystem _fs = null!;

    [SetUp]
    public void Setup()
    {
        _files = new Dictionary<string, string> { ["/root/dir/a.txt"] = "content" };
        _fs = new TestFileSystem(_files);
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task GetPropertiesAsync_RefreshTrue_ReturnsCurrentFileState(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        var file = wrap(_fs).GetFile($"{directory}/a.txt");
        Assert.That((await file.GetPropertiesAsync()).Length, Is.EqualTo("content".Length));

        _files["/root/dir/a.txt"] = "new content";
        Assert.That((await file.GetPropertiesAsync(refresh: true)).Length, Is.EqualTo("new content".Length));

        _files.Clear();
        Assert.That((await file.GetPropertiesAsync(refresh: true)).Exists, Is.False);
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task GetPropertiesAsync_RefreshTrue_ReturnsCurrentDirectoryState(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        var node = wrap(_fs).GetDirectory(directory);
        Assert.That((await node.GetPropertiesAsync()).Exists, Is.True);

        _files.Clear();
        Assert.That((await node.GetPropertiesAsync(refresh: true)).Exists, Is.False);
    }

    [Test]
    public async Task GetPropertiesAsync_RefreshTrue_FindsFileInPrecedingFileSystem()
    {
        var files = new Dictionary<string, string>();
        var file = new CompositeFileSystem(new TestFileSystem(files), _fs).GetFile("/root/dir/a.txt");
        Assert.That((await file.GetPropertiesAsync()).Length, Is.EqualTo("content".Length));

        files["/root/dir/a.txt"] = "preceding";
        Assert.That((await file.GetPropertiesAsync(refresh: true)).Length, Is.EqualTo("preceding".Length));
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task GetPropertiesAsync_RefreshTrue_SendsSingleRequest(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        var file = wrap(_fs).GetFile($"{directory}/a.txt");
        await file.GetPropertiesAsync(refresh: true);

        Assert.That(_fs.PropertyRequests, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task GetPropertiesAsync_ListedFile_UsesKnownProperties(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        await foreach (var file in wrap(_fs).GetFilesAsync(directory))
        {
            Assert.That(await file.ExistsAsync(), Is.True);
            Assert.That((await file.GetPropertiesAsync()).Length, Is.EqualTo("content".Length));
        }

        Assert.That(_fs.PropertyRequests, Is.Zero);
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task GetPropertiesAsync_ListedDirectory_UsesKnownProperties(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        var directories = new List<VirtualDirectory>();
        await foreach (var node in wrap(_fs).GetDirectory(directory).Parent!.GetDirectoriesAsync())
            directories.Add(node);

        Assert.That(directories, Has.Count.EqualTo(1));

        Assert.That(await directories[0].ExistsAsync(), Is.True);
        Assert.That(_fs.PropertyRequests, Is.Zero);

        _files.Clear();
        Assert.That((await directories[0].GetPropertiesAsync(refresh: true)).Exists, Is.False);
    }

    [TestCaseSource(nameof(GetFileSystems))]
    public async Task ExistsAsync_AfterOpenRead_DoesNotRepeatFileLookup(Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory)
    {
        var file = wrap(_fs).GetFile($"{directory}/a.txt");
        await using (await file.OpenReadAsync())
            Assert.That(await file.ExistsAsync(), Is.True);

        Assert.That(_fs.PropertyRequests, Is.EqualTo(1));
    }

    private static IEnumerable<TestCaseData> GetFileSystems()
    {
        yield return Create("Provider", fs => fs, "/root/dir");
        yield return Create("Sub", fs => new SubFileSystem("/root", fs), "/dir");
        yield return Create("Prefixed", fs => new PrefixedFileSystem("/prefix", fs), "/prefix/root/dir");
        yield return Create("Readonly", fs => new ReadonlyFileSystem(fs), "/root/dir");
        yield return Create("Globbing", fs => new GlobbingFileSystem(fs, "**/*.txt"), "/root/dir");
        yield return Create("Sub(Globbing)", fs => new SubFileSystem("/root", new GlobbingFileSystem(fs, "**/*.txt")), "/dir");
        yield return Create("Composite", fs => new CompositeFileSystem(new TestFileSystem([]), fs), "/root/dir");
        yield return Create("Composite(Sub(Readonly))", fs => new CompositeFileSystem(new SubFileSystem("/", new ReadonlyFileSystem(fs))), "/root/dir");
    }

    private static TestCaseData Create(string name, Func<IVirtualFileSystem, IVirtualFileSystem> wrap, string directory) =>
        new TestCaseData(wrap, directory).SetArgDisplayNames(name);
}
