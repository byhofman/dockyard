namespace Dockyard.Dashboard.Common;

sealed record ActivityEntry(DateTime Time, string Text, ActivityKind Kind)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public bool IsStep => Kind == ActivityKind.Step;
    public bool IsDetail => Kind == ActivityKind.Detail;
    public bool IsCommand => Kind == ActivityKind.Command;
    public bool IsInfo => Kind == ActivityKind.Info;
    public bool IsError => Kind == ActivityKind.Error;
    public override string ToString() => $"{TimeText}  {(Kind == ActivityKind.Detail ? "  " : "")}{Text}";
}
