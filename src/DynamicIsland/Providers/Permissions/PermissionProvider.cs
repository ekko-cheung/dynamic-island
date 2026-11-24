using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.Providers.Permissions;

public sealed class PermissionProvider(Dispatcher dispatcher) : IActivityProvider, IDisposable
{
    private static readonly TimeSpan ResponseWindow = TimeSpan.FromSeconds(55);
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<PermissionActivity> _pending = [];
    public event EventHandler<ActivityChangedEventArgs>? ActivityChanged;

    public Task StartAsync()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var name = PermissionHook.PipePrefix + identity.User!.Value;
        var listener = CreateListener(name);
        var stopping = _shutdown.Token;
        _ = ListenAsync(name, listener, stopping);
        return Task.CompletedTask;
    }

    private static NamedPipeServerStream CreateListener(string name) => new(name, PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task ListenAsync(string name, NamedPipeServerStream listener, CancellationToken stopping)
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                await listener.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                var connected = listener;
                _ = HandleAsync(connected, stopping);
                listener = CreateListener(name);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        finally { listener.Dispose(); }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken stopping)
    {
        using var connection = pipe;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        deadline.CancelAfter(ResponseWindow);
        var token = deadline.Token;
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
        PermissionActivity? activity = null;
        try
        {
            var source = await reader.ReadLineAsync(token).ConfigureAwait(false);
            var encoded = await reader.ReadLineAsync(token).ConfigureAwait(false);
            activity = Parse(source, encoded);
            var result = "{}";
            if (activity is not null)
            {
                var closed = reader.ReadLineAsync(token).AsTask();
                await dispatcher.InvokeAsync(() => Enqueue(activity), DispatcherPriority.Normal, token);
                var decision = activity.Decision.Task;
                if (await Task.WhenAny((Task)closed, decision).ConfigureAwait(false) == closed && !token.IsCancellationRequested)
                    return;
                if (decision.IsCompletedSuccessfully && decision.Result is ("allow" or "deny") && !token.IsCancellationRequested)
                    result = JsonSerializer.Serialize(new
                    {
                        hookSpecificOutput = new
                        {
                            hookEventName = PermissionHook.Event,
                            decision = decision.Result == "allow" ? (object)new { behavior = "allow" }
                                : new { behavior = "deny", message = "Denied by the user in Dynamic Island." },
                        },
                    });
            }
            // A timed-out hook gets an empty decision and continues through the client's own prompt.
            if (!stopping.IsCancellationRequested)
            {
                await writer.WriteLineAsync(result).ConfigureAwait(false);
                await writer.FlushAsync(stopping).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or FormatException) { }
        finally
        {
            if (activity is not null && !stopping.IsCancellationRequested)
                await dispatcher.InvokeAsync(() => Remove(activity));
        }
    }

    private static PermissionActivity? Parse(string? source, string? encoded)
    {
        if (source is not ("Claude Code" or "Codex") || string.IsNullOrEmpty(encoded) || encoded.Length > 1_000_000)
            return null;
        using var document = JsonDocument.Parse(Convert.FromBase64String(encoded));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || ReadString(root, "hook_event_name") != PermissionHook.Event)
            return null;
        var tool = ReadString(root, "tool_name");
        if (string.IsNullOrWhiteSpace(tool) || tool is "AskUserQuestion" or "ExitPlanMode"
            || !root.TryGetProperty("tool_input", out var input)) return null;

        var cwd = ReadString(root, "cwd");
        var session = ReadString(root, "session_id");
        var details = $"{JsonSerializer.Serialize(input, IndentedJson)}\n\n工作目录  {cwd}\n会话  {session}";
        return new PermissionActivity(source, tool, details);
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void Enqueue(PermissionActivity activity)
    {
        _pending.Add(activity);
        if (_pending.Count == 1)
            ActivityChanged?.Invoke(this, new ActivityChangedEventArgs(activity.Id, activity));
    }

    private void Remove(PermissionActivity activity)
    {
        var wasFirst = ReferenceEquals(_pending.FirstOrDefault(), activity);
        _pending.Remove(activity);
        if (wasFirst)
            ActivityChanged?.Invoke(this, new ActivityChangedEventArgs(activity.Id, _pending.FirstOrDefault()));
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
    }
}
