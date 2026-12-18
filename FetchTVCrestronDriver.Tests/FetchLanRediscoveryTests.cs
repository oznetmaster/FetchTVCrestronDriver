// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

using System.Net;
using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

public sealed class FetchLanRediscoveryTests
{
    private const string MightyMac = "02-01-02-03-04-05";
    private const string MiniMac = "02-01-02-03-04-06";
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [TestCase(true)]
    [TestCase(false)]
    public async Task EachReceiverFollowsItsOwnDhcpChangePastTheCloudGracePeriod(bool mighty)
    {
        string mac = mighty ? MightyMac : MiniMac;
        string oldAddress = mighty ? "192.0.2.20" : "192.0.2.21";
        string newAddress = mighty ? "192.0.2.55" : "192.0.2.60";
        string otherAddress = mighty ? "192.0.2.60" : "192.0.2.55";
        string otherMac = mighty ? MiniMac : MightyMac;
        string? id = mighty ? "uuid:mighty" : null;
        var binding = new FetchLanBinding();
        binding.UseCloudAddress(oldAddress);
        Assert.That(binding.Observe(id, mac, true, true, Start), Is.True);

        DateTime rediscoveredAt = Start.AddSeconds(40);
        Assert.That(binding.Observe(null, otherMac, true, false, rediscoveredAt), Is.False);
        var simulatedLan = new Dictionary<string, string> { [oldAddress] = otherMac, [otherAddress] = otherMac, [newAddress] = mac };
        var changed = await binding.RediscoverAsync(rediscoveredAt, (old, expectedMac, token) =>
        {
            Assert.That(old, Is.EqualTo(oldAddress));
            return FetchLanNeighbors.VerifyUniqueAsync([otherAddress, old, newAddress], expectedMac,
                (ip, _) => Task.FromResult(simulatedLan.ContainsKey(ip)), ip => simulatedLan[ip], token);
        }, CancellationToken.None);

        Assert.That(changed, Is.True);
        Assert.That(binding.Address, Is.EqualTo(newAddress));
        Assert.That(binding.Evidence, Is.EqualTo("ping, verified MAC"));
        Assert.That(FetchLanPresence.KeepOnline(TimeSpan.FromSeconds(45), Start.AddSeconds(45) - binding.LastSeenAt), Is.True);
        binding.UseCloudAddress(oldAddress);
        Assert.That(binding.Address, Is.EqualTo(newAddress), "still using the last verified local address during the outage");
        Assert.That(binding.Observe(id, mac, true, false, Start.AddSeconds(50)), Is.True);
        binding.UseCloudAddress(newAddress);
        Assert.That(binding.Observe(id, mac, true, true, Start.AddSeconds(55)), Is.True);
    }

    [Test]
    public async Task UnverifiedAddressCannotTeachTheDriverTheOtherBoxIdentityDuringAnOutage()
    {
        var binding = new FetchLanBinding();
        binding.UseCloudAddress("192.0.2.20");
        Assert.That(binding.Observe(null, MightyMac, true, false, Start), Is.True, "legacy ping grace at the last cloud IP");
        Assert.That(binding.NeedsIdentity, Is.True);
        Assert.That(await binding.RediscoverAsync(Start, (_, _, _) => throw new AssertionException("Unexpected discovery"),
            CancellationToken.None), Is.False);
    }

    [Test]
    public async Task BindingRejectsAnAmbiguousOrUnreachableMacAndThrottlesRediscovery()
    {
        var binding = new FetchLanBinding();
        binding.UseCloudAddress("192.0.2.20");
        binding.Observe("uuid:mighty", MightyMac, true, true, Start);
        const string first = "192.0.2.55", second = "192.0.2.56";
        Assert.That(await binding.RediscoverAsync(Start, (_, mac, token) =>
            FetchLanNeighbors.VerifyUniqueAsync([first, second], mac, (_, _) => Task.FromResult(true),
                _ => MightyMac, token), CancellationToken.None), Is.False);
        Assert.That(await binding.RediscoverAsync(Start.AddSeconds(10), (_, _, _) =>
            throw new AssertionException("Unexpected discovery"), CancellationToken.None), Is.False);
        Assert.That(await binding.RediscoverAsync(Start.AddSeconds(20), (_, mac, token) =>
            FetchLanNeighbors.VerifyUniqueAsync([first], mac, (_, _) => Task.FromResult(false),
                _ => MightyMac, token), CancellationToken.None), Is.False);
        Assert.That(binding.Address, Is.EqualTo("192.0.2.20"));
    }

    [Test]
    public void LinuxArpParsingUsesCompleteUnambiguousEntriesAndLimitsProbesToTheLocalSubnet()
    {
        string[] lines =
        [
            "IP address      HW type  Flags    HW address           Mask  Device",
            "192.0.2.20   0x1  0x2  02:01:02:03:04:05  *  eth0",
            "192.0.2.21   0x1  0x0  00:00:00:00:00:00  *  eth0",
            "192.0.2.22   0x1  0x2  02:01:02:03:04:06  *  eth0",
            "192.0.2.22   0x1  0x2  02:01:02:03:04:05  *  eth1"
        ];
        var table = FetchLanNeighbors.ReadLinux(lines).ToArray();
        Assert.That(FetchLanNeighbors.GetMac(IPAddress.Parse("192.0.2.20"), table), Is.EqualTo(MightyMac));
        Assert.That(FetchLanNeighbors.GetMac(IPAddress.Parse("192.0.2.21"), table), Is.Null);
        Assert.That(FetchLanNeighbors.GetMac(IPAddress.Parse("192.0.2.22"), table), Is.Null);
        var targets = FetchLanNeighbors.ProbeTargets(IPAddress.Parse("192.0.2.17"), 0xfffffff0u, IPAddress.Parse("192.0.2.20"));
        Assert.That(targets, Has.Count.EqualTo(12));
        Assert.That(targets.First().ToString(), Is.EqualTo("192.0.2.18"));
        Assert.That(targets.Last().ToString(), Is.EqualTo("192.0.2.30"));
        Assert.That(FetchLanNeighbors.ProbeTargets(IPAddress.Parse("192.0.2.17"), 0xfffffff0u,
            IPAddress.Parse("192.0.2.55")), Is.Empty);
    }
}
