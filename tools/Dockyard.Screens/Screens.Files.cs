using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Dockyard.Dashboard;
using Dockyard.Dashboard.Common;
using Dockyard.Dashboard.Features.Resources;
using Dockyard.Dashboard.Parts.Files;
using Dockyard.Dashboard.Shell;
using Dockyard.Dashboard.Store;
using Dockyard.Engine;
using Dockyard.Engine.Transport;
using Dockyard.Dashboard.Tests;
using static Dockyard.Dashboard.Tests.Fictive;

namespace Dockyard.Screens;

// The image and volume files, drawn by the real views over fictive data.
static partial class Screens
{
    public static readonly string[] FileNames = [ "image-details", "image-scan", "image-files", "image-file-open", "volume-mac", "volume-windows", "volume-linux", "volume-files" ];

    public static void RenderFile(string name, string folder)
    {
        var shell = TestShell.New();
        Control view;
        if (name == "image-scan")
        {
            var vm = ScannableImages(shell, []);
            vm.ScanCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            view = new ImagesView { DataContext = vm };
        }
        else if (name.StartsWith("image", StringComparison.Ordinal))
        {
            var vm = TestSections.Images(shell, Session("dockyard", "unix:///nonexistent.sock"));
            Set(vm, "images", new List<ImageSummary>
            {
                new() { Id = "sha256:3f1c9a7be2d4" + new string('0', 52), RepoTags = ["contoso/web:2.4"], Size = 116_000_000, Created = When.ToUnixTimeSeconds() },
                new() { Id = "sha256:8b20e4c1aa90" + new string('0', 52), RepoTags = ["fabrikam/worker:1.0"], Size = 74_500_000, Created = When.AddDays(-9).ToUnixTimeSeconds() },
                new() { Id = "sha256:c4d5e6f7a8b9" + new string('0', 52), RepoTags = ["northwind/db-tools:latest"], Size = 9_800_000, Created = When.AddDays(-30).ToUnixTimeSeconds() },
            });
            Call(vm, "Recompute");
            vm.Selected = vm.Rows[0];
            if (name != "image-details")
            {
                var files = new FileBrowserViewModel(ImageFiles(), _ => { });
                Set(vm, "Files", files);
                vm.SelectedTab = ImagesViewModel.FilesTab;
                files.EnsureLoaded();
                Dispatcher.UIThread.RunJobs();
                Dispatcher.UIThread.RunJobs();
                var app = files.Rows.First(r => r.Name == "app");
                files.Selected = app;
                Dispatcher.UIThread.RunJobs();
                if (name == "image-file-open") files.Selected = files.Rows.First(r => r.Name == "appsettings.json");
                Dispatcher.UIThread.RunJobs();
            }
            view = new ImagesView { DataContext = vm };
        }
        else
        {
            var (host, context, endpoint) = name switch
            {
                "volume-windows" => (HostOs.Windows, "linux", "npipe:////./pipe/dockyard_linux"),
                "volume-linux" => (HostOs.Linux, "default", "unix:///var/run/docker.sock"),
                _ => (HostOs.MacOS, "dockyard", "unix:///nonexistent.sock"),
            };
            var vm = new VolumesViewModel(shell.Notices, Session(context, endpoint)) { Host = host };
            Set(vm, "volumes", new List<Volume>
            {
                new() { Name = "contoso-db", Driver = "local", Mountpoint = "/var/lib/docker/volumes/contoso-db/_data" },
                new() { Name = "fabrikam-uploads", Driver = "local", Mountpoint = "/var/lib/docker/volumes/fabrikam-uploads/_data" },
            });
            Call(vm, "Recompute");
            vm.Selected = vm.Rows[0];
            if (name == "volume-files")
            {
                var files = new FileBrowserViewModel(VolumeFiles(), _ => { }, () => Task.CompletedTask);
                Set(vm, "Files", files);
                vm.SelectedTab = VolumesViewModel.FilesTab;
                files.EnsureLoaded();
                Dispatcher.UIThread.RunJobs();
            }
            view = new VolumesView { DataContext = vm };
        }

        var window = new Window { Width = 1100, Height = 640, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }
}
