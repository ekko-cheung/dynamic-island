using System.IO;
using System.Text.Json.Nodes;
using DynamicIsland.Providers.Claude;

namespace DynamicIsland.Providers.Permissions;

internal static class PermissionHooksInstaller
{
    private static string CodexHooksPath()
    {
        var directory = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(directory))
            directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        return Path.Combine(directory, "hooks.json");
    }

    private static HookConfiguration Configuration(string source) => new(
        source == "Codex" ? CodexHooksPath() : ClaudeHooksInstaller.SettingsPath,
        [PermissionHook.Event], PermissionHook.OwnsCommand);

    public static bool IsInstalled(string source) => Configuration(source).GetState() == HookInstallState.Installed;

    public static void SetInstalled(string source, bool enabled)
    {
        var config = Configuration(source);
        if (!enabled)
        {
            config.Uninstall();
            return;
        }

        config.Install(_ => new JsonObject
        {
            ["type"] = "command",
            ["command"] = PermissionHook.Command(source),
            ["timeout"] = PermissionHook.TimeoutSeconds,
        });
    }
}
