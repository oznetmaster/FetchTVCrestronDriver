// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

using System.Reflection;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;
using FetchTVClient;
using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class DriverTests
{
    [Test]
    public void CommandsAreUnambiguous()
    {
        var ids = typeof(Receiver).GetMethods().Select(m => m.GetCustomAttribute<EntityCommandAttribute>()?.Id)
            .OfType<string>().ToList();
        Assert.That(ids, Is.Unique);
        Assert.That(ids, Does.Not.Contain("menuButton:home"));
        Assert.That(ids, Does.Not.Contain("mediaMenuButton:subtitle"));
        Assert.That(ids, Is.SupersetOf(new[]{"devicePower:on","devicePower:off","mediaDevice:route",
            "menuButton:up","menuButton:back","menuButton:info","menuButton:menu","mediaMenuButton:guide","numericKeypad:number",
            "mediaChannel:set","mediaChannel:up","mediaChannel:down","mediaPlayback:play","mediaPlayback:pause",
            "mediaPlayback:playPause","mediaPlayback:record","fetchText"}));
    }

    [Test]
    public void FeedbackIsPublished()
    {
        var ids = typeof(Receiver).GetProperties().Select(p => p.GetCustomAttribute<EntityPropertyAttribute>()?.Id)
            .OfType<string>().ToList();
        Assert.That(ids, Is.Unique);
        Assert.That(ids, Is.SupersetOf(new[]{"mediaDevice:activeRoutes","mediaDevice:connectors","devicePower:state",
            "mediaChannel:current","mediaChannel:name","onlineIndicator:isOnline","fetchTitle","fetchPlayback","mediaPlayback:status"}));
    }

    [TestCase("LIVE", Receiver.PlaybackStatus.Other)]
    [TestCase("PLAYING", Receiver.PlaybackStatus.Play)]
    [TestCase("PAUSED", Receiver.PlaybackStatus.Pause)]
    [TestCase("IDLE", Receiver.PlaybackStatus.Stop)]
    [TestCase("UNREPORTED", null)]
    public void LiveTvIsDistinctFromPausablePlayback(string state, Receiver.PlaybackStatus? expected) =>
        Assert.That(Receiver.PlaybackStatusFrom(state), Is.EqualTo(expected));

    [TestCase(18, 0, 0, false)]
    [TestCase(18, 23, 23, false)]
    [TestCase(18, 18, 0, true)]
    [TestCase(18, 23, 18, true)]
    public void LivePauseUsesTheFetchSourceRoute(int source, int video, int audio, bool routed)
    {
        string zones = $$"""
            [{"CurrentVideoSourceId":23,"CurrentAudioSourceId":23},
             {"CurrentVideoSourceId":{{video}},"CurrentAudioSourceId":{{audio}}}]
            """;
        Assert.That(FetchPauseRouteGuard.IsFetchRouted(source, zones), Is.EqualTo(routed));
    }

    [TestCase("[{\"CurrentVideoSourceId\":\"18\"}]", true)]
    [TestCase("[null,{\"CurrentVideoSourceId\":null,\"CurrentAudioSourceId\":18}]", true)]
    [TestCase("[{}, {\"CurrentVideoSourceId\":null}]", false)]
    public void LivePauseAllowsOptionalAndQuotedRouteIds(string zones, bool routed) =>
        Assert.That(FetchPauseRouteGuard.IsFetchRouted(18, zones), Is.EqualTo(routed));

    [TestCase("[]")]
    [TestCase("null")]
    public void LivePauseRejectsAnEmptyRouteResponse(string zones) =>
        Assert.Throws<InvalidDataException>(() => FetchPauseRouteGuard.IsFetchRouted(18, zones));

    [Test]
    public void UsesPinnedClientVersion()
    {
        var version = typeof(FetchRemote).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!;
        Assert.That(version.InformationalVersion.Split('+')[0], Is.EqualTo("1.0.2-beta.3"));
    }

    [TestCase(12, null, true)]
    [TestCase(35, null, false)]
    [TestCase(180, 5, true)]
    [TestCase(180, 25, false)]
    public void TemporaryCloudLossUsesBoundedGraceAndFreshLanEvidence(int outage, int? evidenceAge, bool expected)
        => Assert.That(FetchLanPresence.KeepOnline(TimeSpan.FromSeconds(outage),
            evidenceAge.HasValue ? TimeSpan.FromSeconds(evidenceAge.Value) : null), Is.EqualTo(expected));

    [TestCase(null, null, true, "ping")]
    [TestCase("uuid:mini", null, true, "ping")]
    [TestCase("uuid:mini", "uuid:other", true, null)]
    [TestCase("uuid:mini", "uuid:MINI", false, "Fetch LAN service")]
    [TestCase(null, null, false, null)]
    public void PingCanKeepTheCloudReportedAddressOnlineWithoutAFetchService(
        string? knownIdentity, string? reportedIdentity, bool pingReplied, string? expectedEvidence)
    {
        string? evidence = FetchLanPresence.GetEvidence(knownIdentity, reportedIdentity, pingReplied);
        Assert.That(evidence, Is.EqualTo(expectedEvidence));
        Assert.That(FetchLanPresence.KeepOnline(TimeSpan.FromSeconds(56), evidence == null ? null : TimeSpan.Zero),
            Is.EqualTo(expectedEvidence != null));
    }

    [TestCase("Fetch Technologies Co., Ltd", "Fetch DLNA1.5 DMS", "uuid:mighty", "uuid:mighty")]
    [TestCase("Hybroad", "H626T", "uuid:mini", "uuid:mini")]
    [TestCase("Hybroad", "Other", "uuid:other", null)]
    [TestCase("Hybroad", "M681T", "", null)]
    public void LanPresenceRequiresARecognisedDeviceAndIdentifier(string manufacturer, string model, string id, string? expected)
    {
        string xml = $"<root xmlns='urn:schemas-upnp-org:device-1-0'><device><manufacturer>{manufacturer}</manufacturer>" +
            $"<modelName>{model}</modelName><UDN>{id}</UDN></device></root>";
        Assert.That(FetchLanPresence.ReadIdentity(xml), Is.EqualTo(expected));
    }

    [Test]
    public async Task LanPresenceDecodesTheFetchXmlWithAQuotedUtf8Header()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <root xmlns="urn:schemas-upnp-org:device-1-0"><device>
            <manufacturer>Fetch Technologies Co., Ltd</manufacturer>
            <modelName>Fetch DLNA1.5 DMS</modelName><UDN>uuid:mighty</UDN>
            </device></root>
            """;
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(xml));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/xml") { CharSet = "\"utf-8\"" };
        Assert.That(await FetchLanPresence.ReadIdentityAsync(content), Is.EqualTo("uuid:mighty"));
    }

    [Test]
    public void CredentialsMaskedAndNoDefaults()
    {
        var dll = typeof(Receiver).Assembly;
        using var file = dll.GetManifestResourceStream(dll.GetManifestResourceNames().Single(n => n.EndsWith("Driver.json", StringComparison.Ordinal)))!;
        var manifest = JsonSerializer.Deserialize<DriverManifest>(file)!;
        Assert.That(manifest.GeneralInformation.DeviceType, Is.EqualTo("Cable Box"));
        foreach (var id in new[]{"ActivationCode","Pin"})
        {
            var entry = manifest.ConfigurationSteps.Items.Single(item => item.Id == id);
            Assert.That(entry.Masked, Is.True);
            Assert.That(entry.DefaultValue, Is.Null);
        }
    }

    [TestCase("21","21")]
    [TestCase("lounge","21")]
    [TestCase("Mini",null)]
    [TestCase("Bad",null)]
    public void DoesNotSelectAmbiguousNames(string input, string? expected)
    {
        Terminal[] boxes = [new("21","Lounge"), new("22","Mini"), new("23","Mini")];
        Assert.That(Receiver.Resolve(boxes,input)?.Id, Is.EqualTo(expected));
    }

    private sealed record DriverManifest(DriverInformation GeneralInformation, DriverConfiguration ConfigurationSteps);
    private sealed record DriverInformation(string DeviceType);
    private sealed record DriverConfiguration(DriverConfigurationItem[] Items);
    private sealed record DriverConfigurationItem(string Id, bool Masked, object? DefaultValue);
}
