using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DynamicIsland.Providers.Permissions;

namespace DynamicIsland.Providers.Codex;

internal static partial class CodexHooksInstaller
{
    [GeneratedRegex(@"127\.0\.0\.1:\d+/codex\s")]
    private static partial Regex OurCommand();

    internal static string SettingsPath
    {
        get
        {
            var directory = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            return Path.Combine(directory, "hooks.json");
        }
    }

    private static HookConfiguration Configuration => new(SettingsPath,
        ["UserPromptSubmit", "PreToolUse", "PostToolUse", "Stop", "Interrupt", "SessionEnd"], OurCommand().IsMatch);

    public static HookInstallState GetState() => Configuration.GetState();

    public static void Install(int port) => Configuration.Install(_ => new JsonObject
    {
        ["type"] = "command",
        ["command"] = $"curl.exe --disable --noproxy 127.0.0.1 --silent --max-time 2 --output NUL -X POST http://127.0.0.1:{port}/codex -H \"Content-Type: application/json\" --data-binary \"@-\"",
        ["timeout"] = 3,
    });

    public static void Uninstall() => Configuration.Uninstall();
}
