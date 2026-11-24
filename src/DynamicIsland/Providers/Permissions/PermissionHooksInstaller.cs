using System.Text.Json.Nodes;
using DynamicIsland.Providers.Claude;
using DynamicIsland.Providers.Codex;

namespace DynamicIsland.Providers.Permissions;

internal static class PermissionHooksInstaller
{
    private static HookConfiguration Configuration(string source) => new(
        source == "Codex" ? CodexHooksInstaller.SettingsPath : ClaudeHooksInstaller.SettingsPath,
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
