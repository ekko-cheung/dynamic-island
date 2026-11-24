using DynamicIsland.Core;

namespace DynamicIsland.Providers.Permissions;

public sealed class PermissionActivity(string source, string tool, string details) : IslandActivity
{
    public override string Id => "permission-request";
    public override ActivityKind Kind => ActivityKind.Permission;
    public override int Priority => 11;

    public string Title => $"{source} · {tool}";
    public string Details { get; } = details;
    internal TaskCompletionSource<string> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
