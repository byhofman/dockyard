namespace Dockyard.Tray;

sealed class TrayMenuItem
{
    public string Header { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public bool IsSeparator { get; init; }
    public bool IsRadio { get; init; }
    public bool? IsChecked { get; set; }
    public Action? Click { get; init; }
    public List<TrayMenuItem> Items { get; } = [];
}
