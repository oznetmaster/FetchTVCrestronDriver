// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

using Crestron.DeviceDrivers.EntityModel;
using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.SDK;
using Crestron.DeviceDrivers.SDK.EntityModel;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;
using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver : ReflectedAttributeDriverEntity
{
    private readonly object sync = new();
    private readonly IComponentLogger log;
    private volatile BoxState state = new();
    private volatile string status = "Not configured";
    private Session? current;
    private volatile FetchPauseRouteGuard? routeGuard;
    private volatile string routeDecision = "";
    private bool disposed;
    internal DataDrivenConfigurationController Configuration { get; }

    internal Receiver(DriverControllerCreationArgs args, DriverImplementationResources resources)
        : base(DriverController.RootControllerId)
    {
        log = resources.Logger.GetComponentLogger(LoggingConstants.ComponentTypeOther, "Fetch TV");
        var settings = DataDrivenConfigurationControllerArgs.FromResources(args, resources, ControllerId);
        Configuration = new DelegateDataDrivenConfigurationController(settings, Apply, null, null);
    }

    [EntityProperty(Id = "deviceInformation:manufacturer")] public string Manufacturer => "Fetch";
    [EntityProperty(Id = "deviceInformation:model")] public string Model => "Fetch TV Mighty and Mini";
    [EntityProperty(Id = "deviceInformation:uxCategory")] public string Category => "Cable Box";
    [EntityProperty(Id = "onlineIndicator:isOnline")] public bool Online => lastOnline;
    [EntityProperty(Id = "readyIndicator:isReady")] public bool Ready => lastOnline;
    [EntityProperty(Id = "devicePower:state")] public PowerState? Power => lastPower;
    [EntityProperty(Id = "mediaChannel:current")] public string ChannelNumber => NumberOf(state);
    [EntityProperty(Id = "mediaChannel:name")] public string ChannelName => state.ActiveChannel?.Name ?? "";
    [EntityProperty(Id = "fetchTitle")] public string Title => state.Title;
    [EntityProperty(Id = "fetchPlayback")] public string Playback => state.Playback;
    [EntityProperty(Id = "mediaPlayback:status")] public PlaybackStatus? MediaPlaybackStatus => lastPlaybackStatus;
    [EntityProperty(Id = "fetchModel")] public string Hardware => state.Model;
    [EntityProperty(Id = "fetchStatus")] public string Status => status;
    [EntityProperty(Id = "fetchLivePauseGuardEnabled")] public bool LivePauseGuardEnabled => routeGuard != null;
    [EntityProperty(Id = "fetchLivePauseDecision")] public string LivePauseDecision => routeDecision;

    private static string NumberOf(BoxState s) => s.ActiveChannel?.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    private static PowerState? AsPower(BoxState s) => s.Standby switch { true => PowerState.Off, false => PowerState.On, _ => null };
    private static PlaybackStatus? StatusOf(BoxState s) => s.Online && s.Standby != true ? PlaybackStatusFrom(s.Playback) : null;

    internal static PlaybackStatus? PlaybackStatusFrom(string playback) => playback switch
    {
        "PLAYING" => PlaybackStatus.Play,
        "PAUSED" => PlaybackStatus.Pause,
        "IDLE" => PlaybackStatus.Stop,
        "REWIND" => PlaybackStatus.ReverseScan,
        "FORWARD" => PlaybackStatus.ForwardScan,
        // The SDK has no live-TV status. Other keeps broadcast viewing distinct from DVR playback.
        "LIVE" => PlaybackStatus.Other,
        _ => null
    };

    private sealed class Session(string code, string pin, string id)
    {
        internal readonly string Code = code, Pin = pin, Target = id;
        internal readonly CancellationTokenSource Stop = new();
        internal FetchRemote? Remote;
        internal Task Tail = Task.CompletedTask;
        internal int Pending;
        internal DateTime? CloudLostAt;
        internal BoxState? LastCloudState;
        internal string LastCloudAddress = "";
    }

    private ConfigurationItemErrors? Apply(DataDrivenConfigurationController.ApplyConfigurationAction action,
        string step, IDictionary<string, DriverEntityValue?> values)
    {
        lock (sync)
        {
            if (disposed) return null;
            if (action == DataDrivenConfigurationController.ApplyConfigurationAction.ClearValues)
            {
                routeGuard = null;
                Reset();
                return null;
            }
            string Field(string key, string? prior) => values.TryGetValue(key, out var v) && v.HasValue && v.Value.TryGetValue(out string s)
                ? s?.Trim() ?? "" : prior ?? "";
            var code = Field("ActivationCode", current?.Code);
            var pin = Field("Pin", current?.Pin);
            var id = Field("Terminal", current?.Target);
            var errors = new Dictionary<string,string>();
            if (code.Length == 0) errors["ActivationCode"] = "Enter a Fetch ID or activation code.";
            if (pin.Length != 4 || pin.Any(c => c < '0' || c > '9')) errors["Pin"] = "Enter four digits.";
            if (id.Length == 0) errors["Terminal"] = "Enter the terminal ID or a unique receiver name.";
            var settings = ReadLivePauseSettings(values, errors);
            if (errors.Count != 0) return new ConfigurationItemErrors(errors, null);
            if (settings != routeGuard?.Settings)
            {
                bool prior = LivePauseGuardEnabled;
                routeGuard = settings == null ? null : new FetchPauseRouteGuard(settings, message => log.Warning(message), PublishRouteDecision);
                NotifyPropertyChanged("fetchLivePauseGuardEnabled", new DriverEntityValue(prior), new DriverEntityValue(LivePauseGuardEnabled));
            }
            if (current != null && current.Code == code && current.Pin == pin && current.Target == id && !current.Stop.IsCancellationRequested) return null;
            Reset();
            var session = new Session(code, pin, id);
            current = session;
            _ = Task.Run(() => RunAsync(session));
            _ = Task.Run(() => MonitorPresenceAsync(session));
            _ = Task.Run(() => WatchSourceSelectionAsync(session));
            return null;
        }
    }

    private void PublishRouteDecision(string decision)
    {
        var previous = routeDecision;
        routeDecision = decision;
        if (previous != decision)
            NotifyPropertyChanged("fetchLivePauseDecision", new DriverEntityValue(previous), new DriverEntityValue(decision));
    }

    private FetchPauseRouteSettings? ReadLivePauseSettings(IDictionary<string, DriverEntityValue?> values,
        IDictionary<string, string> errors)
    {
        var old = routeGuard?.Settings;
        const string enabledKey = "EnableLivePauseRoutingGuard";
        bool enabled = old != null;
        if (values.TryGetValue(enabledKey, out var toggle) &&
            (!toggle.HasValue || !toggle.Value.TryGetValue(out enabled)))
            errors[enabledKey] = "Select whether to enable the live TV pause workaround.";
        if (!enabled) return null;

        string Text(string key, string fallback) => values.TryGetValue(key, out var value) && value.HasValue &&
            value.Value.TryGetValue(out string text) ? text ?? "" : fallback;
        const string deviceKey = "HomeFetchDeviceId", sourceKey = "HomeFetchSourceId", hostKey = "ProcessorSshHost", userKey = "ProcessorSshUserName",
            passwordKey = "ProcessorSshPassword", fingerprintKey = "ProcessorSshFingerprint";
        string number = Text(deviceKey, old?.DeviceId.ToString() ?? "").Trim();
        string sourceText = Text(sourceKey, old?.SourceId?.ToString() ?? "").Trim();
        string host = Text(hostKey, old?.Host ?? "").Trim();
        string user = Text(userKey, old?.User ?? "").Trim();
        string password = Text(passwordKey, old?.Password ?? "");
        string fingerprint = Text(fingerprintKey, old?.Fingerprint ?? "").Trim();
        if (fingerprint.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) fingerprint = fingerprint.Substring(7);
        fingerprint = fingerprint.TrimEnd('=');
        if (!int.TryParse(number, out int deviceId) || deviceId <= 0) errors[deviceKey] = "Enter the Home device ID of this Fetch driver.";
        int? sourceId = null;
        if (sourceText.Length != 0)
        {
            if (int.TryParse(sourceText, out int source) && source > 0) sourceId = source;
            else errors[sourceKey] = "Enter the Home media source ID for this Fetch driver.";
        }
        if (host.Length != 0 && Uri.CheckHostName(host) == UriHostNameType.Unknown) errors[hostKey] = "Enter the processor IP address or host name.";
        if (user.Length == 0) errors[userKey] = "Enter the processor SSH user name.";
        if (password.Length == 0) errors[passwordKey] = "Enter the processor SSH password.";
        try
        {
            if (fingerprint.Length != 43 || Convert.FromBase64String(fingerprint + "=").Length != 32)
                errors[fingerprintKey] = "Enter a verified SHA-256 host key fingerprint.";
        }
        catch (FormatException) { errors[fingerprintKey] = "Enter a verified SHA-256 host key fingerprint."; }
        return errors.Count == 0 ? new FetchPauseRouteSettings(deviceId, sourceId, host, user, password, fingerprint) : null;
    }

    internal static Terminal? Resolve(IEnumerable<Terminal> boxes, string input)
    {
        var exact = boxes.FirstOrDefault(t => t.Id == input);
        if (exact != null) return exact;
        var matches = boxes.Where(t => string.Equals(t.Name, input, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private async Task RunAsync(Session session)
    {
        var token = session.Stop.Token;
        var delay = 10;
        var device = Guid.NewGuid().ToString("N").Substring(0,16);
        while (!token.IsCancellationRequested)
        {
            bool permanent = false;
            try
            {
                lock (sync)
                    if (session.CloudLostAt == null) UpdateStatus(session, "Connecting");
                using var remote = await FetchRemote.ConnectAsync(session.Code, session.Pin, device, token).ConfigureAwait(false);
                var target = Resolve(remote.Terminals, session.Target);
                if (target == null)
                {
                    Publish(session, new BoxState(), "Enter a unique terminal ID");
                    session.Stop.Cancel();
                    return;
                }
                remote.Changed += s =>
                {
                    if (s.Online) delay = 10;
                    if (s.Online) Publish(session, s, "Receiver reporting");
                    else MarkCloudUnavailable(session);
                };
                lock (sync)
                {
                    if (current != session) return;
                    session.Remote = remote;
                }
                await remote.MonitorAsync(target.Id, token).ConfigureAwait(false);
            }
            catch (Exception) when (token.IsCancellationRequested) { return; }
            catch (SignInException) { permanent = true; }
            catch (Exception e) { log.Warning("Fetch connection interrupted (" + e.GetType().Name + ")."); }
            finally { lock (sync) session.Remote = null; }
            if (permanent)
            {
                Publish(session, new BoxState(), "Sign-in rejected. Check settings.");
                session.Stop.Cancel();
                return;
            }
            MarkCloudUnavailable(session);
            try { await Task.Delay(TimeSpan.FromSeconds(delay), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            delay = Math.Min(delay * 2, 300);
        }
    }

    private void MarkCloudUnavailable(Session session)
    {
        lock (sync)
        {
            if (current != session || disposed || session.CloudLostAt.HasValue) return;
            session.CloudLostAt = DateTime.UtcNow;
            UpdateStatus(session, lastOnline ? "Reconnecting to Fetch cloud" : "Waiting for receiver");
        }
    }

    private async Task MonitorPresenceAsync(Session session)
    {
        var token = session.Stop.Token;
        var binding = new FetchLanBinding();
        try
        {
            using var lan = new FetchLanPresence();
            while (!token.IsCancellationRequested)
            {
                string address;
                DateTime? outage;
                lock (sync)
                {
                    if (current != session || disposed) return;
                    address = session.LastCloudAddress;
                    outage = session.CloudLostAt;
                }
                binding.UseCloudAddress(address);
                if (binding.Address.Length > 0 && (outage.HasValue || binding.NeedsIdentity))
                {
                    bool ping = await FetchLanPresence.RepliesToPingAsync(binding.Address, token).ConfigureAwait(false);
                    string? mac = FetchLanNeighbors.ReadMac(binding.Address);
                    string? found = await lan.ReadIdentityAsync(binding.Address, token).ConfigureAwait(false);
                    bool foundAtCurrentAddress;
                    lock (sync)
                    {
                        if (current != session || disposed) return;
                        // A new cloud report may arrive while the LAN probes are in flight.
                        if (session.LastCloudAddress != address || session.CloudLostAt != outage) continue;
                        foundAtCurrentAddress = binding.Observe(found, mac, ping, !outage.HasValue, DateTime.UtcNow);
                    }
                    if (outage.HasValue && !foundAtCurrentAddress &&
                        await binding.RediscoverAsync(DateTime.UtcNow, FetchLanNeighbors.FindAsync, token).ConfigureAwait(false))
                        log.Info($"Fetch LAN rediscovered the receiver at {binding.Address} using its verified MAC.");
                }

                lock (sync)
                {
                    if (current != session || disposed) return;
                    if (outage.HasValue && session.CloudLostAt == outage && session.LastCloudState is { } cached &&
                        session.LastCloudAddress == address)
                    {
                        var now = DateTime.UtcNow;
                        if (binding.Evidence != null && now - binding.LastSeenAt < FetchLanPresence.LanEvidenceLifetime)
                        {
                            string message = $"Receiver reachable on LAN ({binding.Evidence}). Reconnecting to Fetch cloud.";
                            if (lastOnline) UpdateStatus(session, message);
                            else Publish(session, cached, message, fromCloud: false);
                        }
                        else if (lastOnline && !FetchLanPresence.KeepOnline(now - outage.Value, now - binding.LastSeenAt))
                            Publish(session, new BoxState(), "Receiver unreachable", fromCloud: false);
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }


    private void UpdateStatus(Session session, string message)
    {
        lock (sync)
        {
            if (session != current || disposed || status == message) return;
            string previous = status;
            status = message;
            NotifyPropertyChanged("fetchStatus", new DriverEntityValue(previous), new DriverEntityValue(message));
        }
    }

    // Keep rapid digit presses ordered. Commands queued against an old socket are never replayed.
    private void Queue(Func<FetchRemote, CancellationToken, Task> command) => _ = QueueAsync(command);

    private Task QueueAsync(Func<FetchRemote, CancellationToken, Task> command)
    {
        lock (sync)
        {
            if (current is not Session session || session.Remote is not FetchRemote remote || session.CloudLostAt.HasValue || session.Pending >= 16)
                return Task.CompletedTask;
            session.Pending++;
            var expires = DateTime.UtcNow.AddSeconds(3);
            session.Tail = session.Tail.ContinueWith(async _ =>
            {
                try
                {
                    lock (sync)
                        if (current != session || session.Remote != remote || session.CloudLostAt.HasValue || DateTime.UtcNow > expires) return;
                    await command(remote, session.Stop.Token).ConfigureAwait(false);
                }
                catch (Exception e) { if (!session.Stop.IsCancellationRequested) log.Warning("Fetch command skipped (" + e.GetType().Name + ")."); }
                finally { lock (sync) session.Pending--; }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return session.Tail;
        }
    }

    private volatile bool lastOnline;
    private PowerState? lastPower;
    private PlaybackStatus? lastPlaybackStatus;
    private void Publish(Session? sender, BoxState next, string message, bool fromCloud = true)
    {
        lock (sync)
        {
            if (sender != current || disposed) return;
            var old = state;
            var prior = status;
            state = next;
            status = message;
            var previousOnline = lastOnline;
            var previousPower = lastPower;
            lastOnline = next.Online;
            lastPower = AsPower(next) ?? (next.Online ? previousPower : null);
            if (fromCloud && next.Online && sender != null)
            {
                sender.LastCloudState = next;
                if (FetchLanPresence.ParseReceiverAddress(next.Address) is { } address)
                    sender.LastCloudAddress = address.ToString();
                sender.CloudLostAt = null;
            }
            if (previousOnline != lastOnline)
            {
                NotifyPropertyChanged("onlineIndicator:isOnline", new DriverEntityValue(previousOnline), new DriverEntityValue(lastOnline));
                NotifyPropertyChanged("readyIndicator:isReady", new DriverEntityValue(previousOnline), new DriverEntityValue(lastOnline));
            }
            if (previousPower != lastPower)
                NotifyPropertyChanged("devicePower:state", CreateValueForObject(previousPower), CreateValueForObject(lastPower));
            var playbackStatus = StatusOf(next);
            if (lastPlaybackStatus != playbackStatus)
                NotifyPropertyChanged("mediaPlayback:status", CreateValueForObject(lastPlaybackStatus), CreateValueForObject(playbackStatus));
            lastPlaybackStatus = playbackStatus;
            void Change(string key, string a, string b)
            {
                if (a != b) NotifyPropertyChanged(key, new DriverEntityValue(a), new DriverEntityValue(b));
            }
            Change("mediaChannel:current", NumberOf(old), NumberOf(next));
            Change("mediaChannel:name", old.ActiveChannel?.Name ?? "", next.ActiveChannel?.Name ?? "");
            Change("fetchTitle", old.Title, next.Title);
            Change("fetchPlayback", old.Playback, next.Playback);
            Change("fetchModel", old.Model, next.Model);
            Change("fetchStatus", prior, message);
        }
    }

    private void Reset()
    {
        var previous = current;
        current = null;
        previous?.Stop.Cancel();
        Publish(null, new BoxState(), "Not configured");
    }

    public override void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            Reset();
        }
        base.Dispose();
    }
}
