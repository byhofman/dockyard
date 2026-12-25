using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using static Dockyard.Dashboard.Tests.Fictive;

namespace Dockyard.Dashboard.Tests;

// Image and volume files and image scans, over fictive data.
[Trait("Kind", "Unit")]
[Trait("Component", "Images")]
[Trait("Component", "Volumes")]
[Trait("Component", "FileBrowser")]
public sealed class ImageFilesAndScanTests
{
    // Any container starting or stopping rebuilds the rows; that must not close what is being looked at.
    [Fact]
    public async Task Files_stay_open_when_the_rows_are_rebuilt_and_close_for_another_item()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ImageFilesAndScanTests).Assembly);
        await session.Dispatch(() =>
        {
            var vm = new VolumesViewModel(new Notices(), Session("dockyard", "unix:///nonexistent.sock"));
            Set(vm, "volumes", new List<Volume> { new() { Name = "contoso-db", Driver = "local" }, new() { Name = "fabrikam", Driver = "local" } });
            Call(vm, "Recompute");
            vm.Selected = vm.Rows[0];
            Set(vm, "Files", new FileBrowserViewModel(VolumeFiles(), _ => { }));
            vm.SelectedTab = VolumesViewModel.FilesTab;
            Call(vm, "Recompute");
            Assert.True(vm.HasFiles);
            vm.Selected = vm.Rows[1];
            Assert.False(vm.HasFiles);
            Assert.Equal(0, vm.SelectedTab);

            var images = TestSections.Images(TestShell.New(), Session("dockyard", "unix:///nonexistent.sock"));
            Set(images, "images", new List<ImageSummary> { new() { Id = "sha256:" + new string('a', 64), RepoTags = ["contoso/web:2.4"] }, new() { Id = "sha256:" + new string('b', 64), RepoTags = ["fabrikam/worker:1.0"] } });
            Call(images, "Recompute");
            images.Selected = images.Rows[0];
            Set(images, "Files", new FileBrowserViewModel(ImageFiles(), _ => { }));
            images.SelectedTab = ImagesViewModel.FilesTab;
            Call(images, "Recompute");
            Assert.True(images.HasFiles);
            images.Selected = images.Rows[1];
            Assert.False(images.HasFiles);
            Assert.Equal(0, images.SelectedTab);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_shows_its_counts_on_the_scan_tab_and_filters_by_severity()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ImageFilesAndScanTests).Assembly);
        await session.Dispatch(() =>
        {
            List<IReadOnlyList<string>> calls = [];
            var opened = new List<string>();
            var vm = ScannableImages(new ShellViewModel(new RecordingSetup(), TestShell.Tools(), TestShell.Registries()) { UrlOpener = opened.Add }, calls);
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(VulnerabilityScanner.UpdateArgs("linux"), calls[^2]);
            Assert.Equal(VulnerabilityScanner.ScanArgs("linux", "contoso/web:2.4"), calls[^1]);
            Assert.Equal(ImagesViewModel.ScanTab, vm.SelectedTab);
            var scan = vm.Scan!;
            Assert.True(scan.HasReport);
            Assert.Equal("Scanned just now", scan.ScannedText);
            Assert.Equal("1 critical, 1 high, 1 medium, 1 low", scan.Summary);
            Assert.Equal(["All 4", "Critical 1", "High 1", "Medium 1", "Low 1"], scan.Filters.Select(f => f.Text));
            Assert.Equal(["lodash", "musl", "busybox", "libssl3"], scan.Rows.Select(r => r.Item.Package));

            var high = scan.Filters.Single(f => f.Severity == Severity.High);
            high.Pick.Execute(high);
            Assert.Equal(["musl"], scan.Rows.Select(r => r.Item.Package));
            Assert.True(scan.Filters.Single(f => f.Severity == Severity.High).IsSelected);
            Assert.Equal("1.2.5-r3 → 1.2.5-r4", scan.Rows[0].Versions);
            scan.OpenCommand.Execute(scan.Rows[0]);
            Assert.Equal(["https://nvd.nist.gov/vuln/detail/CVE-2026-107891"], opened);

        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_is_kept_for_its_image_and_shown_again_when_the_image_is_picked_again()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ImageFilesAndScanTests).Assembly);
        await session.Dispatch(() =>
        {
            List<IReadOnlyList<string>> calls = [];
            var vm = ScannableImages(TestShell.New(), calls);
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.Selected = vm.Rows[1];
            Assert.Equal(ImagesViewModel.ScanTab, vm.SelectedTab);
            Assert.True(vm.Scan!.IsUnscanned);
            Assert.False(vm.Scan.HasReport);

            var scans = calls.Count;
            vm.Selected = vm.Rows[0];
            Assert.True(vm.Scan!.HasReport);
            Assert.Equal("1 critical, 1 high, 1 medium, 1 low", vm.Scan.Summary);
            Assert.Equal("Scanned just now", vm.Scan.ScannedText);
            Assert.Equal(scans, calls.Count);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scan_that_fails_says_the_scanners_last_line()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ImageFilesAndScanTests).Assembly);
        await session.Dispatch(() =>
        {
            var vm = ScannableImages(TestShell.New(), [], exit: 1, output: "", error: "[0001]  WARN unrelated\n[0015] ERROR could not fetch image\n");
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("contoso/web:2.4 could not be scanned: could not fetch image", vm.Scan!.Error);
            Assert.False(vm.Scan.IsScanning);
        }, TestContext.Current.CancellationToken);
    }
}
