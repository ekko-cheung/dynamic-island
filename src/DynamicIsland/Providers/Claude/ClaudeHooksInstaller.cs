using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DynamicIsland.Providers.Permissions;

namespace DynamicIsland.Providers.Claude;

public static partial class ClaudeHooksInstaller
{
    [GeneratedRegex(@"127\.0\.0\.1:\d+/claude")]
    private static partial Regex OurCommand();

    public static string SettingsPath { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    private static HookConfiguration Configuration => new(SettingsPath,
        ["UserPromptSubmit", "PreToolUse", "PostToolUse", "Notification", "Stop", "SessionEnd"], OurCommand().IsMatch);

    public static HookInstallState GetState() => Configuration.GetState();

    public static void Install(int port) => Configuration.Install(_ => new JsonObject
    {
        ["type"] = "command",
        ["command"] = $"curl.exe -s -m 2 -X POST http://127.0.0.1:{port}/claude -H \"Content-Type: application/json\" --data-binary @-",
    });

    public static void Uninstall() => Configuration.Uninstall();
}
