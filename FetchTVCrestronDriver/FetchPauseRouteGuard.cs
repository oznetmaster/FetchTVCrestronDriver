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
	private sealed record Connection (IRouteReader Reader, CancellationToken Stop, Action Recover);
	private Connection? _connection;

	public FetchPauseRouteSettings Settings { get; } = settings;

	internal void Attach (IRouteReader routes, CancellationToken stop, Action recover) =>
		Interlocked.Exchange (ref _connection, new Connection (routes, stop, recover));

	internal void Detach (IRouteReader? routes)
		{
		Connection? current = Volatile.Read (ref _connection);
		if (current != null && ReferenceEquals (routes, current.Reader))
			{
			_ = Interlocked.CompareExchange (ref _connection, null, current);
			}
		}

	// Sample Home at command receipt, independently of the command queue and Fetch's
	// media reply. A later return to this source cannot turn a departure into Pause.
	internal Func<CancellationToken, Task<bool>> CapturePause ()
		{
		Connection? connection = Volatile.Read (ref _connection);
		Task<RouteUse> route = SampleAsync (connection);
		return async token =>
			{
				RouteUse result = await route.ConfigureAwait (false);
				token.ThrowIfCancellationRequested ();
				if (connection == null || connection.Stop.IsCancellationRequested ||
					!ReferenceEquals (connection, Volatile.Read (ref _connection)))
					{
					result = RouteUse.Unknown;
					}

				reportDecision (result switch
					{
						RouteUse.Selected => "Manual live Pause allowed while Fetch is selected",
						RouteUse.Unused => "Live Pause ignored because Fetch is no longer selected",
						_ => "Live Pause withheld because the source at Pause could not be confirmed"
						});
				return result == RouteUse.Selected;
			};
		}

	private async Task<RouteUse> SampleAsync (Connection? connection)
		{
		if (connection == null || connection.Stop.IsCancellationRequested)
			{
			return RouteUse.Unknown;
			}

		try
			{
			// Allow Home to publish the route change, but never wait for an SSH login.
			using var limit = CancellationTokenSource.CreateLinkedTokenSource (connection.Stop);
			limit.CancelAfter (1000);
			await Task.Delay (200, limit.Token).ConfigureAwait (false);
			RouteUse route = await connection.Reader.ReadAsync (limit.Token).ConfigureAwait (false);
			limit.Token.ThrowIfCancellationRequested ();
			return route;
			}
		catch (Exception error)
			{
			if (!connection.Stop.IsCancellationRequested &&
				ReferenceEquals (Interlocked.CompareExchange (ref _connection, null, connection), connection))
				{
				reportError ($"Fetch live Pause route unavailable ({error.GetType ().Name}).");
				connection.Recover ();
				}

			return RouteUse.Unknown;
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