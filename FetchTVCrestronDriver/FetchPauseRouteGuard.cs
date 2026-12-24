// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using HomePlaybackProtection;

using HomeQueueDetection;

namespace FetchTVCrestronDriver;

internal sealed record FetchPauseRouteSettings (int DeviceId, int? SourceId, string Host, string User, string Password, string Fingerprint)
	{
	internal HomeEndpoint Endpoint => new (Host, User, Password, Fingerprint);

	internal QueueTarget Queue => new ("Fetch", "Fetch TV Mighty and Mini", DeviceId);

	public override string ToString () => $"Fetch Home device {DeviceId}";
	}

[JsonNumberHandling (JsonNumberHandling.AllowReadingFromString)]
internal sealed record HomeMediaZone (int? CurrentVideoSourceId, int? CurrentAudioSourceId);

[JsonSerializable (typeof (HomeMediaZone?[]))]
internal sealed partial class HomeMediaZoneJsonContext : JsonSerializerContext
	{
	}

internal sealed class FetchPauseRouteGuard (FetchPauseRouteSettings settings, Action<string> reportError, Action<string> reportDecision)
	{
	private static readonly TimeSpan _queryTimeout = TimeSpan.FromSeconds (8);
	private DateTime _retryAfter;

	public FetchPauseRouteSettings Settings
		{
		get;
		} = settings;

	public async Task<bool> AllowLivePauseAsync (CancellationToken token)
		{
		if (DateTime.UtcNow < _retryAfter)
			{
			return false;
			}

		string stage = "connecting to Home";
		try
			{
			if (Settings.SourceId is not int sourceId)
				{
				throw new InvalidDataException ("The Home media source ID is not configured.");
				}
			// Give Home time to publish the deselection before checking a potentially automatic Pause.
			await Task.Delay (460, token).ConfigureAwait (false);
			using var deadline = CancellationTokenSource.CreateLinkedTokenSource (token);
			deadline.CancelAfter (_queryTimeout);
			using var connection = new FetchHomeRoutes (Settings);
			await connection.ConnectAsync (deadline.Token).ConfigureAwait (false);
			stage = "reading Home room routes";
			var response = await connection.ReadZonesAsync (deadline.Token).ConfigureAwait (false);
			bool routed = IsFetchRouted (sourceId, response);
			reportDecision (routed ? "Manual live Pause allowed while Fetch is selected" : "Live Pause ignored because Fetch is no longer selected");
			return routed;
			}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
			throw;
			}
		catch (Exception error)
			{
			// With the guard enabled, an unknown route must not pause a live broadcast.
			_retryAfter = DateTime.UtcNow.AddSeconds (10);
			string reason = error is InvalidDataException ? error.Message : error.GetType ().Name;
			string message = $"Fetch live Pause withheld while {stage} ({reason}).";
			reportDecision (message);
			reportError (message);
			return false;
			}
		}

	internal static bool IsFetchRouted (int sourceId, string response)
		  => Selection (sourceId, response).Routed;

	internal static (bool Video, bool Routed) Selection (int sourceId, string response)
		{
		HomeMediaZone?[] zones = ReadZones (response);
		bool video = zones.Any (zone => zone?.CurrentVideoSourceId == sourceId);
		return (video, video || zones.Any (zone => zone?.CurrentAudioSourceId == sourceId));
		}

	internal static bool ConfirmedUnused (int sourceId, string response)
		{
		HomeMediaZone?[] zones = ReadZones (response);
		return HomePlaybackProtection.RoomSelection.Check (sourceId, zones,
			 z => z?.CurrentAudioSourceId, z => z?.CurrentVideoSourceId) == HomePlaybackProtection.RouteUse.Unused;
		}

	internal static bool IsFetchVideoSelected (int sourceId, string response)
		 => Selection (sourceId, response).Video;

	private static HomeMediaZone?[] ReadZones (string response)
		{
		HomeMediaZone[]? zones = JsonSerializer.Deserialize (response, HomeMediaZoneJsonContext.Default.HomeMediaZoneArray);
		return zones is not { Length: > 0 } ? throw new InvalidDataException ("Home did not report any room routes.") : zones;
		}
	}

internal sealed class FetchHomeRoutes (FetchPauseRouteSettings settings) : HomeConsole (settings.Endpoint), IRouteReader
	{
	private readonly SemaphoreSlim _reads = new (1, 1);

	internal async Task<string> ReadZonesAsync (CancellationToken token)
		{
		await _reads.WaitAsync (token).ConfigureAwait (false);
		try
			{
			return Encoding.UTF8.GetString (await ReadJsonAsync ("ch media list Zones", '[', token).ConfigureAwait (false));
			}
		finally
			{
			_ = _reads.Release ();
			}
		}

	internal static RouteUse Use (int source, string zones) =>
		  FetchPauseRouteGuard.IsFetchRouted (source, zones) ? RouteUse.Selected :
		  FetchPauseRouteGuard.ConfirmedUnused (source, zones) ? RouteUse.Unused : RouteUse.Unknown;

	public async Task<RouteUse> ReadAsync (CancellationToken token) =>
		 settings.SourceId is int source ? Use (source, await ReadZonesAsync (token).ConfigureAwait (false)) : RouteUse.Unknown;

	internal override async Task<int> ReadSelectionAsync (CancellationToken token) => settings.SourceId is not int source
			? throw new InvalidDataException ("Fetch source ID required.")
			: FetchPauseRouteGuard.IsFetchVideoSelected (source, await ReadZonesAsync (token).ConfigureAwait (false))
			 ? source : 0;
	}