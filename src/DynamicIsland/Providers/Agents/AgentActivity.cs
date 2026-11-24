using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Core;

namespace DynamicIsland.Providers.Agents;

public enum AgentState { Running, WaitingInput, Done }

/// <summary>One coding agent session and its current status.</summary>
public sealed partial class AgentActivity(ActivityKind kind, string sessionId, string project) : IslandActivity
{
    private static readonly Brush RunningBrush = Frozen("#FFD97757");
    private static readonly Brush CodexRunningBrush = Frozen("#FF8EACFF");
    private static readonly Brush WaitingBrush = Frozen("#FFFFD60A");
    private static readonly Brush DoneBrush = Frozen("#FF30D158");

    public override string Id { get; } = $"{kind}-{sessionId}";
    public override ActivityKind Kind => kind;

    // Waiting for the user outranks the island's ambient items; running/done sit just above media.
    public override int Priority => State == AgentState.WaitingInput ? 8 : 3;

    public string Source => kind == ActivityKind.Codex ? "Codex" : "Claude";
    public string Project { get; } = project;
    public string Title => string.IsNullOrEmpty(Project) ? Source : $"{Source} · {Project}";
    public string SatelliteStatus => Kind == ActivityKind.Codex ? $"{Source} {StateText}" : StateText;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(AccentBrush), nameof(SatelliteStatus))] private AgentState _state;
    [ObservableProperty] private string _message = "";

    public event EventHandler? StateChanged;

    public string StateText => State switch
    {
        AgentState.Running => "运行中",
        AgentState.WaitingInput => "等待输入",
        _ => "已完成",
    };

    public Brush AccentBrush => State switch
    {
        AgentState.Running => Kind == ActivityKind.Codex ? CodexRunningBrush : RunningBrush,
        AgentState.WaitingInput => WaitingBrush,
        _ => DoneBrush,
    };

    public void Set(AgentState state, string message)
    {
        var changed = State != state;
        State = state;
        Message = message;
        Touch();
        if (changed) StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static Brush Frozen(string color)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
        brush.Freeze();
        return brush;
    }
}
