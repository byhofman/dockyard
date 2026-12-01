namespace Dockyard.Dashboard.Features.Setup;

sealed record SettingGroup(string Title, IReadOnlyList<SettingItem> Items)
{
    public string Header => Title.ToUpperInvariant();
}
