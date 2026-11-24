using System.Text;

namespace DynamicIsland.Providers.Permissions;

internal static class PermissionHook
{
    public const string Event = "PermissionRequest";
    public const int TimeoutSeconds = 65;
    public const string PipePrefix = "DynamicIsland.PermissionRequest.";
    private const string CommandPrefix = "powershell.exe -NoProfile -NonInteractive -EncodedCommand ";

    public static string Command(string source)
    {
        // The ASCII command line works with both PowerShell and Git Bash as the hook shell.
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $pipe = $null
            $decision = '{}'
            try {
                $utf8 = [Text.UTF8Encoding]::new($false)
                [Console]::InputEncoding = $utf8
                $identity = [Security.Principal.WindowsIdentity]::GetCurrent().User
                $rights = [IO.Pipes.PipeAccessRights]::ReadWrite -bor [IO.Pipes.PipeAccessRights]::ReadPermissions
                $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', ('{{PipePrefix}}' + $identity.Value),
                    $rights, [IO.Pipes.PipeOptions]::None, [Security.Principal.TokenImpersonationLevel]::Identification,
                    [IO.HandleInheritability]::None)
                $pipe.Connect(700)
                if ($pipe.GetAccessControl().GetOwner([Security.Principal.SecurityIdentifier]) -eq $identity) {
                    $writer = [IO.StreamWriter]::new($pipe, $utf8)
                    $writer.WriteLine('{{source}}')
                    $writer.WriteLine([Convert]::ToBase64String($utf8.GetBytes([Console]::In.ReadToEnd())))
                    $writer.Flush()
                    $reader = [IO.StreamReader]::new($pipe, $utf8)
                    $response = $reader.ReadLine()
                    if ($response) { $decision = $response }
                }
            } catch {
                # Leave the approval to the client if the island is unavailable.
            } finally {
                if ($pipe) { $pipe.Dispose() }
            }
            [Console]::WriteLine($decision)
            """;
        return CommandPrefix + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    public static bool OwnsCommand(string command)
    {
        if (!command.StartsWith(CommandPrefix, StringComparison.Ordinal)) return false;
        try
        {
            var script = Encoding.Unicode.GetString(Convert.FromBase64String(command[CommandPrefix.Length..]));
            return script.Contains(PipePrefix, StringComparison.Ordinal);
        }
        catch (FormatException) { return false; }
    }
}
