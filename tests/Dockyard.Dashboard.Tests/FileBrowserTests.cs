using System.Text;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Engine;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "FileBrowser")]
public sealed class FileBrowserTests
{
    static FileEntry File(string name) => new(name, false, 4, null, DateTimeOffset.UnixEpoch, default, 0, 0);

    sealed class Source(bool canWrite) : IFileSource
    {
        public readonly Dictionary<string, TaskCompletionSource<FileContent>> Reads = [];
        public readonly List<(string Name, string Content)> Writes = [];
        public bool Slow { get; init; }

        public string Root => "/etc";
        public bool CanWrite => canWrite;
        public Task<IReadOnlyList<FileEntry>> ListAsync(string directory, IProgress<string> status, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FileEntry>>([File("fstab"), File("hosts")]);
        public Task<FileContent> ReadAsync(string path, int maxBytes, CancellationToken ct)
        {
            var read = new TaskCompletionSource<FileContent>();
            Reads[path] = read;
            if (!Slow) Answer(path);
            return read.Task;
        }
        public void Answer(string path) => Reads[path].SetResult(new FileContent(Encoding.UTF8.GetBytes("text of " + path), false, File(path[(path.LastIndexOf('/') + 1)..])));
        public Task SaveToAsync(string path, Stream destination, CancellationToken ct) => Task.CompletedTask;
        public Task WriteAsync(string directory, string name, Stream content, FileEntry? like, CancellationToken ct)
        {
            Writes.Add((name, new StreamReader(content).ReadToEnd()));
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    static FileBrowserViewModel Browse(Source source)
    {
        var vm = new FileBrowserViewModel(source, _ => { });
        vm.EnsureLoaded();
        return vm;
    }

    [Fact]
    public void A_file_opens_to_look_at_and_is_changed_only_after_Edit()
    {
        var source = new Source(canWrite: true);
        var vm = Browse(source);

        vm.Selected = vm.Rows.First(r => r.Name == "hosts");

        Assert.Equal("text of /etc/hosts", vm.Text);
        Assert.False(vm.IsEditing);
        Assert.True(vm.CanEdit);

        vm.EditCommand.Execute(null);
        vm.Text = "changed";
        vm.CancelEditCommand.Execute(null);
        Assert.Equal("text of /etc/hosts", vm.Text);
        Assert.False(vm.IsEditing);

        vm.EditCommand.Execute(null);
        vm.Text = "changed";
        vm.SaveCommand.Execute(null);
        Assert.Equal([("hosts", "changed")], source.Writes);
        Assert.False(vm.IsEditing);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void Files_that_cannot_be_written_offer_no_Edit()
    {
        var vm = Browse(new Source(canWrite: false));

        vm.Selected = vm.Rows.First(r => r.Name == "hosts");

        Assert.Equal("text of /etc/hosts", vm.Text);
        Assert.False(vm.CanEdit);
    }

    [Fact]
    public void The_preview_shows_the_last_picked_file_even_when_an_earlier_read_finishes_later()
    {
        var source = new Source(canWrite: true) { Slow = true };
        var vm = Browse(source);

        vm.Selected = vm.Rows.First(r => r.Name == "fstab");
        Assert.Equal("fstab", vm.OpenName);
        vm.Selected = vm.Rows.First(r => r.Name == "hosts");
        Assert.Equal("hosts", vm.OpenName);

        source.Answer("/etc/hosts");
        source.Answer("/etc/fstab");

        Assert.Equal("hosts", vm.OpenName);
        Assert.Equal("text of /etc/hosts", vm.Text);
        Assert.False(vm.Busy);
    }
}
