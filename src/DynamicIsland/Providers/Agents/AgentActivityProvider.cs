using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Providers.Agents;

/// <summary>The fields used from Claude Code and Codex lifecycle hooks.</summary>
public sealed record AgentHookEvent(
    [property: JsonPropertyName("hook_event_name")] string? EventName,
    [property: JsonPropertyName("session_id")] string? SessionId,
    [property: JsonPropertyName("cwd")] string? Cwd,
    [property: JsonPropertyName("tool_name")] string? ToolName,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("notification_type")] string? NotificationType);

/// <summary>
/// Turns agent hook events into per-session activities:
/// prompt/tool events mean running, a permission prompt means waiting for input, Stop means done.
/// </summary>
public sealed class AgentActivityProvider(ActivityKind kind) : IActivityProvider
{
    private static readonly TimeSpan DoneShowFor = TimeSpan.FromSeconds(10);
    // Esc-interrupts and crashes never send Stop, so unfinished sessions expire instead of lingering forever.
    private static readonly TimeSpan RunningExpiry = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WaitingExpiry = TimeSpan.FromMinutes(30);

    private sealed record Session(AgentActivity Activity, DispatcherTimer Timer);

    private readonly Dictionary<string, Session> _sessions = [];

    public event EventHandler<ActivityChangedEventArgs>? ActivityChanged;

    public Task StartAsync() => Task.CompletedTask;

    /// <summary>UI thread only.</summary>
    public void Report(AgentHookEvent e)
    {
        if (kind == ActivityKind.Codex && string.IsNullOrEmpty(e.SessionId)) return;
        var id = string.IsNullOrEmpty(e.SessionId) ? "default" : e.SessionId;
        switch (e.EventName)
        {
            case "UserPromptSubmit":
                Set(id, e.Cwd, AgentState.Running, "");
                break;
            case "PreToolUse" or "PostToolUse":
                Set(id, e.Cwd, AgentState.Running, string.IsNullOrEmpty(e.ToolName) ? "" : $"正在使用 {e.ToolName}");
                break;
            case "Notification" when kind == ActivityKind.Claude:
                // "Claude is waiting for your input" is the idle reminder after Stop; Done already covered it.
                if (e.NotificationType is "idle_prompt" or "auth_success" ||
                    e.Message?.Contains("waiting for your input", StringComparison.OrdinalIgnoreCase) == true) break;
                Set(id, e.Cwd, AgentState.WaitingInput, e.Message ?? "");
                break;
            case "Stop":
                Set(id, e.Cwd, AgentState.Done, "");
                break;
            case "Interrupt" when kind == ActivityKind.Codex:
            case "SessionEnd":
                Remove(id);
                break;
        }
    }

    private void Set(string id, string? cwd, AgentState state, string message)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            var activity = new AgentActivity(kind, id, ProjectName(cwd));
            var timer = new DispatcherTimer();
            timer.Tick += (_, _) => Remove(id);
            session = new Session(activity, timer);
            _sessions[id] = session;
        }

        session.Activity.Set(state, message);
        session.Timer.Stop();
        session.Timer.Interval = state switch
        {
            AgentState.Done => DoneShowFor,
            AgentState.WaitingInput => WaitingExpiry,
            _ => RunningExpiry,
        };
        session.Timer.Start();
        ActivityChanged?.Invoke(this, new ActivityChangedEventArgs(session.Activity.Id, session.Activity));
    }

    private void Remove(string id)
    {
        if (!_sessions.Remove(id, out var session)) return;
        session.Timer.Stop();
        ActivityChanged?.Invoke(this, new ActivityChangedEventArgs(session.Activity.Id, null));
    }

    private static string ProjectName(string? cwd)
    {
        return Path.GetFileName(cwd?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? "");
    }
}
