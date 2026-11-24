using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Providers.Permissions;

public enum HookInstallState { NotInstalled, Partial, Installed }

/// <summary>
/// Edits the island's hook registrations while preserving other settings and hooks.
/// </summary>
internal sealed class HookConfiguration(string path, string[] events, Func<string, bool> ownsCommand)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep non-ASCII text readable, don't rewrite & < > etc.
    };

    /// <exception cref="InvalidOperationException">The settings file exists but isn't something we can safely edit.</exception>
    public HookInstallState GetState()
    {
        var hooks = Load()?["hooks"] as JsonObject;
        var present = events.Count(e => hooks?[e] is JsonArray list && list.Any(HasOurHook));
        return present == 0 ? HookInstallState.NotInstalled
            : present == events.Length ? HookInstallState.Installed
            : HookInstallState.Partial;
    }

    public void Install(Func<string, JsonObject> createHook)
    {
        var root = Load() ?? [];
        var hooks = GetOrAddObject(root, "hooks");

        foreach (var name in events)
        {
            var list = GetOrAddArray(hooks, name);
            var hook = createHook(name);
            if (IsAlreadyInstalled(list, hook)) continue;

            RemoveOurHooks(list); // e.g. an older port
            list.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(hook),
            });
        }
        Save(root);
    }

    public void Uninstall()
    {
        var root = Load();
        if (root?["hooks"] is not JsonObject hooks) return;

        var changed = false;
        foreach (var name in events)
        {
            if (hooks[name] is not JsonArray list) continue;
            if (!RemoveOurHooks(list)) continue;
            changed = true;
            if (list.Count == 0) hooks.Remove(name);
        }
        if (!changed) return;

        if (hooks.Count == 0) root.Remove("hooks");
        Save(root);
    }

    private bool IsOurHook(JsonNode? hook) =>
        hook is JsonObject o && o["command"] is JsonValue v && v.TryGetValue<string>(out var command) && ownsCommand(command);

    private bool HasOurHook(JsonNode? entry) =>
        entry is JsonObject { } e && e["hooks"] is JsonArray inner && inner.Any(IsOurHook);

    private bool IsAlreadyInstalled(JsonArray list, JsonObject hook)
    {
        var ours = list.OfType<JsonObject>()
            .SelectMany(e => e["hooks"] is JsonArray inner ? inner : [])
            .Where(IsOurHook)
            .ToList();
        return ours.Count == 1 && JsonNode.DeepEquals(ours[0], hook);
    }

    /// <summary>Removes only our hook objects; an entry is dropped only if that leaves it with no hooks.</summary>
    private bool RemoveOurHooks(JsonArray list)
    {
        var removed = false;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] is not JsonObject entry || entry["hooks"] is not JsonArray inner) continue;
            var removedHere = false;
            for (var j = inner.Count - 1; j >= 0; j--)
            {
                if (!IsOurHook(inner[j])) continue;
                inner.RemoveAt(j);
                removedHere = true;
            }
            removed |= removedHere;
            if (removedHere && inner.Count == 0 && !entry.Any(p => p.Key != "hooks" && p.Key != "matcher"))
                list.RemoveAt(i);
        }
        return removed;
    }

    private JsonObject? Load()
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonNode.Parse(text) as JsonObject
                ?? throw new InvalidOperationException($"{Path.GetFileName(path)} 的顶层不是对象。");
        }
        catch (JsonException)
        {
            // Strict parse on purpose: comments or trailing commas would be lost on rewrite.
            throw new InvalidOperationException($"{Path.GetFileName(path)} 无法按标准 JSON 解析。");
        }
    }

    private static JsonObject GetOrAddObject(JsonObject parent, string key)
    {
        if (parent[key] is null) parent[key] = new JsonObject();
        return parent[key] as JsonObject ?? throw new InvalidOperationException($"配置里的 {key} 必须是对象。");
    }

    private static JsonArray GetOrAddArray(JsonObject parent, string key)
    {
        if (parent[key] is null) parent[key] = new JsonArray();
        return parent[key] as JsonArray ?? throw new InvalidOperationException($"配置里的 hooks.{key} 必须是数组。");
    }

    private void Save(JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);

        // Write beside the target and swap, so a crash never leaves a half-written settings file.
        var temp = path + ".island-tmp";
        File.WriteAllText(temp, root.ToJsonString(WriteOptions));
        File.Move(temp, path, overwrite: true);
    }
}
