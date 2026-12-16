// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Renci.SshNet;

namespace FetchTVCrestronDriver;

internal sealed record FetchPauseRouteSettings(int DeviceId, int? SourceId, string Host, string User, string Password, string Fingerprint)
{
    public override string ToString() => $"Fetch Home device {DeviceId}";
}

[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
internal sealed record HomeMediaZone(int? CurrentVideoSourceId, int? CurrentAudioSourceId);

[JsonSerializable(typeof(HomeMediaZone?[]))]
internal sealed partial class HomeMediaZoneJsonContext : JsonSerializerContext { }

internal sealed class FetchPauseRouteGuard(FetchPauseRouteSettings settings, Action<string> reportError, Action<string> reportDecision)
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(8);
    private DateTime retryAfter;
    public FetchPauseRouteSettings Settings { get; } = settings;

    public async Task<bool> AllowLivePauseAsync(CancellationToken token)
    {
        if (DateTime.UtcNow < retryAfter) return false;
        string stage = "connecting to Home";
        try
        {
            if (Settings.SourceId is not int sourceId)
                throw new InvalidDataException("The Home media source ID is not configured.");
            // Give Home time to publish the deselection before checking a potentially automatic Pause.
            await Task.Delay(460, token).ConfigureAwait(false);
            string host = Settings.Host.Length != 0 ? Settings.Host : Dns.GetHostEntry(Dns.GetHostName()).AddressList
                .First(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address)).ToString();
            using var ssh = new SshClient(host, Settings.User, Settings.Password);
            ssh.ConnectionInfo.Timeout = QueryTimeout;
            ssh.HostKeyReceived += (_, key) => key.CanTrust = string.Equals(
                key.FingerPrintSHA256.TrimEnd('='), Settings.Fingerprint, StringComparison.Ordinal);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(QueryTimeout);
            var connection = Task.Run(() => ssh.Connect());
            if (await Task.WhenAny(connection, Task.Delay(Timeout.Infinite, deadline.Token)).ConfigureAwait(false) != connection)
            {
                _ = connection.ContinueWith(fault => _ = fault.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                deadline.Token.ThrowIfCancellationRequested();
            }
            await connection.ConfigureAwait(false);
            using var shell = ssh.CreateShellStream("xterm", 152, 28, 1024, 768, 65536);
            shell.WriteLine("enableprogramcmd");
            stage = "reading Home room routes";
            var response = await ReadJsonAsync(shell, "ch media list Zones", '[', deadline.Token).ConfigureAwait(false);
            bool routed = IsFetchRouted(sourceId, response);
            reportDecision(routed ? "Manual live Pause allowed while Fetch is selected" : "Live Pause ignored because Fetch is no longer selected");
            return routed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            // With the guard enabled, an unknown route must not pause a live broadcast.
            retryAfter = DateTime.UtcNow.AddSeconds(10);
            string reason = error is InvalidDataException ? error.Message : error.GetType().Name;
            string message = $"Fetch live Pause withheld while {stage} ({reason}).";
            reportDecision(message);
            reportError(message);
            return false;
        }
    }

    internal static bool IsFetchRouted(int sourceId, string response)
    {
        var zones = JsonSerializer.Deserialize(response, HomeMediaZoneJsonContext.Default.HomeMediaZoneArray);
        if (zones is not { Length: > 0 }) throw new InvalidDataException("Home did not report any room routes.");
        return zones.Any(zone => zone?.CurrentVideoSourceId == sourceId || zone?.CurrentAudioSourceId == sourceId);
    }

    private static async Task<string> ReadJsonAsync(ShellStream shell, string command, char start, CancellationToken token)
    {
        if (shell.DataAvailable) shell.Read();
        shell.WriteLine(command);
        var lineBuffer = new StringBuilder();
        var json = new StringBuilder();
        int depth = 0;
        bool quoted = false, escaped = false;
        // The Crestron console may interleave diagnostics with a formatted JSON response.
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!shell.DataAvailable)
            {
                await Task.Delay(45, token).ConfigureAwait(false);
                continue;
            }
            foreach (char ch in shell.Read())
            {
                if (json.Length + lineBuffer.Length >= 1024 * 1024)
                    throw new InvalidDataException("Home media query exceeded the response limit.");
                if (ch != '\n') { lineBuffer.Append(ch); continue; }
                string line = lineBuffer.ToString().Trim();
                lineBuffer.Clear();
                if (line.Length == 0 ||
                    json.Length == 0 && (line[0] != start || start == '[' && line.Length > 1 && line[1] != '{' && line[1] != ']') ||
                    line.Contains(" [INFO] ") || line.Contains(" [ERROR] ") || line.Contains(" [WARNING] ")) continue;
                foreach (char value in line)
                {
                    json.Append(value);
                    if (escaped) { escaped = false; continue; }
                    if (quoted && value == '\\') { escaped = true; continue; }
                    if (value == '"') { quoted = !quoted; continue; }
                    if (quoted) continue;
                    if (value is '{' or '[') depth++;
                    else if ((value is '}' or ']') && --depth == 0) return json.ToString();
                }
                json.Append('\n');
            }
        }
    }
}
