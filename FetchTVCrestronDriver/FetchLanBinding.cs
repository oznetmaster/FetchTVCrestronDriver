// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

namespace FetchTVCrestronDriver;

internal sealed class FetchLanBinding
{
    private static readonly TimeSpan DiscoveryInterval = TimeSpan.FromSeconds(20);
    private string cloudAddress = "";
    private string? identity;
    private string? mac;
    private DateTime nextDiscovery;

    internal string Address { get; private set; } = "";
    internal string? Evidence { get; private set; }
    internal DateTime? LastSeenAt { get; private set; }
    internal bool NeedsIdentity => mac == null;

    internal void UseCloudAddress(string address)
    {
        if (cloudAddress == address) return;
        cloudAddress = address;
        if (Address == address) return;
        Address = address;
        identity = null;
        mac = null;
        nextDiscovery = default;
        ClearEvidence();
    }

    internal bool Observe(string? observedId, string? observedMac, bool pingReplied, bool cloudOnline, DateTime now)
    {
        bool identifiedByMac = mac != null && Same(mac, observedMac);
        if ((mac != null && observedMac != null && !identifiedByMac) ||
            (identity != null && observedId != null && !Same(identity, observedId) && !identifiedByMac))
        {
            ClearEvidence();
            return false;
        }

        bool identifiedByDescription = identity != null && Same(identity, observedId);
        bool canLearn = cloudOnline && Address == cloudAddress;
        if (canLearn)
        {
            identity ??= observedId;
            if (pingReplied || observedId != null) mac ??= observedMac;
        }

        string? observation = identifiedByDescription || (canLearn || identifiedByMac) && observedId != null ? "Fetch LAN service" :
            pingReplied && (canLearn || identifiedByMac || mac == null && Address == cloudAddress) ? "ping" : null;
        if (observation == null) return false;
        Evidence = observation;
        LastSeenAt = now;
        return true;
    }

    internal async Task<bool> RediscoverAsync(DateTime now, Func<string, string, CancellationToken, Task<string?>> find,
        CancellationToken token)
    {
        if (mac is not { } knownMac || now < nextDiscovery) return false;
        nextDiscovery = now + DiscoveryInterval;
        string? candidate = await find(Address, knownMac, token).ConfigureAwait(false);
        if (candidate == null) return false;
        Address = candidate;
        Evidence = "ping, verified MAC";
        LastSeenAt = now;
        return true;
    }

    private void ClearEvidence()
    {
        Evidence = null;
        LastSeenAt = null;
    }

    private static bool Same(string first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
