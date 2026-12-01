using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Dockyard.Dashboard.Controls;
using Dockyard.Dashboard.Store;

namespace Dockyard.Dashboard.Features.Containers;

public partial class ContainersView : UserControl
{
    static readonly FilePickerFileType ComposeFiles = new("Compose files")
    {
        Patterns = ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml", "*.yaml", "*.yml"],
    };

    PanelLayout? layout;

    public ContainersView()
    {
        InitializeComponent();
        layout = new PanelLayout(Root, Splitter, DetailHost, "containers.detail");
        List.ContainerPrepared += (_, e) =>
        {
            if (List.Items[e.Index] is ContainerItem item) ViewModel?.SetVisible(item.Id, true);
        };
        List.ContainerClearing += (_, e) =>
        {
            if (e.Container.DataContext is ContainerItem item) ViewModel?.SetVisible(item.Id, false);
        };
        List.KeyDown += OnListKeyDown;
    }

    ContainersViewModel? ViewModel => DataContext as ContainersViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.PickComposeFile = () => PickComposeFile(this);
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ContainersViewModel.HasDetail)) layout?.Apply(vm.HasDetail);
            };
        }
        layout?.Apply(ViewModel?.HasDetail == true);
    }

    internal static async Task<string?> PickComposeFile(Visual from)
    {
        if (TopLevel.GetTopLevel(from)?.StorageProvider is not { } storage) return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open compose file",
            AllowMultiple = false,
            FileTypeFilter = [ComposeFiles],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        if (vm.HasMany)
        {
            if (e.Key is not (Key.Delete or Key.Back)) return;
            vm.RemovePickedCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (vm.SelectedProject is { } project)
        {
            switch (e.Key)
            {
                case Key.Right when !project.IsExpanded:
                case Key.Left when project.IsExpanded:
                case Key.Enter:
                    vm.ToggleProjectCommand.Execute(project);
                    break;
                case Key.S: vm.ProjectStartStopCommand.Execute(project); break;
                case Key.R: vm.ProjectRestartCommand.Execute(project); break;
                case Key.Delete or Key.Back: vm.ProjectDownCommand.Execute(project); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        if (vm.Selected is not { } item) return;
        switch (e.Key)
        {
            case Key.S: vm.ToggleCommand.Execute(item); break;
            case Key.R: vm.RestartCommand.Execute(item); break;
            case Key.E: vm.ExecCommand.Execute(item); break;
            case Key.L or Key.Enter when vm.Detail is ContainerDetailViewModel d: d.SelectedTab = 0; break;
            case Key.Delete or Key.Back: vm.AskRemoveCommand.Execute(item); break;
            default: return;
        }
        e.Handled = true;
    }
}
