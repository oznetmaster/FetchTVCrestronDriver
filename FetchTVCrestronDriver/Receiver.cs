// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.EntityModel;
using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.SDK;
using Crestron.DeviceDrivers.SDK.EntityModel;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver : ReflectedAttributeDriverEntity
	{
	// The SDK validates configuration synchronously. Only the desired values
	// are protected here. All running session state belongs to the event loop.
	private readonly object _configurationGate = new ();
	private readonly ReceiverLoop _loop;
	private Desired? _requested;

	private sealed record Desired (string Code, string Pin, string Target, FetchPauseRouteSettings? Guard, bool Resume, bool Stable)
		{
		public override string ToString () => nameof (Desired);
		}

	private sealed record Published (PowerState? Power, PlaybackStatus? Playback);

	private volatile Published _published = new (null, null);
	private readonly IComponentLogger _log;
	private volatile BoxState _state = new ();
	private volatile string _recoveryTimeline = "";

	[EntityProperty (Id = "fetchRecoveryTimeline")]
	public string LastRecoveryTimeline => _recoveryTimeline;

	private volatile string _status = "Not configured";
	private Session? _current;
	private readonly HomePlaybackProtection.ResumeOnSelection _resume = new ();
	private volatile FetchPauseRouteGuard? _routeGuard;
	private volatile string _routeDecision = "";
	private int _closed;

	private bool Disposed => Volatile.Read (ref _closed) != 0;

	internal DataDrivenConfigurationController Configuration
		{
		get;
		}

	internal Receiver (DriverControllerCreationArgs args, DriverImplementationResources resources)
		: base (DriverController.RootControllerId)
		{
		_log = resources.Logger.GetComponentLogger (LoggingConstants.ComponentTypeOther, "Fetch TV");
		_driverId = args.DriverId.ToString ();
		_historyWriter = new ReceiverLoop (StorageFailed);
		_loop = new ReceiverLoop (error => _log.Warning ("Fetch transition failed (" + error.GetType ().Name + ")."));
		_commandHistory = new CommandHistory (ScheduleCommandHistory);
		_readiness = new HomeMediaAvailability.MediaAvailability (new object (), value => _loop.Post (() => SetReady (value)));
		var settings = DataDrivenConfigurationControllerArgs.FromResources (args, resources, ControllerId);
		Configuration = new DelegateDataDrivenConfigurationController (settings, Apply, null, null);
		}

	[EntityProperty (Id = "deviceInformation:manufacturer")]
	public string Manufacturer => "Fetch";

	[EntityProperty (Id = "deviceInformation:model")]
	public string Model => "Fetch TV Mighty and Mini";

	[EntityProperty (Id = "deviceInformation:uxCategory")]
	public string Category => "Cable Box";

	[EntityProperty (Id = "onlineIndicator:isOnline")]
	public bool Online => _lastOnline;

	[EntityProperty (Id = "readyIndicator:isReady")]
	public bool Ready => _lastReady;

	[EntityProperty (Id = "devicePower:state")]
	public PowerState? Power => _published.Power;

	[EntityProperty (Id = "mediaChannel:current")]
	public string ChannelNumber => NumberOf (_state);

	[EntityProperty (Id = "mediaChannel:name")]
	public string ChannelName => _state.ActiveChannel?.Name ?? "";

	[EntityProperty (Id = "fetchTitle")]
	public string Title => _state.Title;

	[EntityProperty (Id = "fetchPlayback")]
	public string Playback => _state.Playback;

	[EntityProperty (Id = "mediaPlayback:status")]
	public PlaybackStatus? MediaPlaybackStatus => _published.Playback;

	[EntityProperty (Id = "fetchModel")]
	public string Hardware => _state.Model;

	[EntityProperty (Id = "fetchStatus")]
	public string Status => _status;

	[EntityProperty (Id = "fetchLivePauseGuardEnabled")]
	public bool LivePauseGuardEnabled => _routeGuard != null;

	[EntityProperty (Id = "fetchLivePauseDecision")]
	public string LivePauseDecision => _routeDecision;

	private static string NumberOf (BoxState s) => s.ActiveChannel?.Number.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "";

	private static PowerState? AsPower (BoxState s) => s.Standby switch { true => PowerState.Off, false => PowerState.On, _ => null };

	private static PlaybackStatus? StatusOf (BoxState s) => s.Online && s.Standby != true ? PlaybackStatusFrom (s.Playback) : null;

	internal static PlaybackStatus? PlaybackStatusFrom (string playback) => playback switch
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

	private sealed class Session (string code, string pin, string id)
		{
		internal readonly string _code = code;
		internal readonly string _pin = pin;
		internal readonly string _target = id;
		internal readonly CancellationTokenSource _stop = new ();
		internal readonly SemaphoreSlim _routeChanged = new (0, 1);
		internal DateTime? _cloudLostAt;
		internal Connection? _active;
		internal int _failures;
		internal readonly RecoveryTimeline _timeline = new ();
		internal readonly ReceiverRetry _retry = new ();
		internal readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew ();
		internal readonly SemaphoreSlim _presenceChanged = new (0, 1);

		internal void SignalPresence ()
			{
			if (_presenceChanged.CurrentCount == 0)
				{
				_ = _presenceChanged.Release ();
				}
			}

		internal BoxState? _lastCloudState;
		internal string _lastCloudAddress = "";
		}

	private ConfigurationItemErrors? Apply (DataDrivenConfigurationController.ApplyConfigurationAction action,
		string step, IDictionary<string, DriverEntityValue?> values)
		{
		lock (_configurationGate)
			{
			if (Disposed)
				{
				return null;
				}

			if (action == DataDrivenConfigurationController.ApplyConfigurationAction.ClearValues)
				{
				_requested = null;
				_loop.Post (ClearConfiguration);
				return null;
				}

			string Field (string key, string? prior) => values.TryGetValue (key, out DriverEntityValue? v) && v.HasValue && v.Value.TryGetValue (out string s)
				? s?.Trim () ?? "" : prior ?? "";
			var code = Field ("ActivationCode", _requested?.Code);
			var pin = Field ("Pin", _requested?.Pin);
			var id = Field ("Terminal", _requested?.Target);
			var errors = new Dictionary<string, string> ();
			if (code.Length == 0)
				{
				errors["ActivationCode"] = "Enter a Fetch ID or activation code.";
				}

			if (pin.Length != 4 || pin.Any (c => c is < '0' or > '9'))
				{
				errors["Pin"] = "Enter four digits.";
				}

			if (id.Length == 0)
				{
				errors["Terminal"] = "Enter the terminal ID or a unique receiver name.";
				}

			FetchPauseRouteSettings? settings = ReadLivePauseSettings (values, errors);
			const string RESUME_KEY = HomePlaybackProtection.ResumeOnSelection.OPTION;
			bool autoResume = _requested?.Resume ?? false;
			if (values.TryGetValue (RESUME_KEY, out DriverEntityValue? choice) &&
				(!choice.HasValue || !choice.Value.TryGetValue (out autoResume)))
				{
				errors[RESUME_KEY] = "Choose whether to resume on source selection.";
				}

			if (autoResume && settings?.SourceId == null)
				{
				errors[RESUME_KEY] = "Enable live pause routing and specify the Home source ID to resume.";
				}

			bool stable = _requested?.Stable ?? false;
			if (values.TryGetValue ("EnableStableAvailability", out DriverEntityValue? option) &&
				(!option.HasValue || !option.Value.TryGetValue (out stable)))
				{
				errors["EnableStableAvailability"] = "Select whether to protect availability.";
				}

			if (errors.Count != 0)
				{
				return new ConfigurationItemErrors (errors, null);
				}

			var next = new Desired (code, pin, id, settings, autoResume, stable);
			_requested = next;
			_loop.Post (() => Configure (next));
			return null;
			}
		}

	private void SetTimeline (string value)
		{
		string previous = _recoveryTimeline;
		_recoveryTimeline = value;
		NotifyPropertyChanged ("fetchRecoveryTimeline", new DriverEntityValue (previous), new DriverEntityValue (value));
		}

	private void ClearConfiguration ()
		{
		_resume.Configure (false);
		SetProtection (false);
		_routeGuard = null;
		ReportControl (true);
		Reset ();
		_historyStore = null;
		_completed = [];
		PublishHistory ();
		SetTimeline ("");
		SetIncident (CloudIncident._empty, false);
		}

	private void Configure (Desired next)
		{
		if (Disposed)
			{
			return;
			}

		(string? code, string? pin, string? id, FetchPauseRouteSettings? settings, bool autoResume, bool stable) = next;
		if (_resume.Enabled != autoResume)
			{
			_resume.Configure (autoResume);
			}

		SetProtection (stable);
		bool changed = settings != _routeGuard?.Settings;
		if (changed)
			{
			bool prior = LivePauseGuardEnabled;
			_routeGuard = settings == null ? null : new FetchPauseRouteGuard (settings, message => _log.Warning (message), decision => _loop.Post (() => PublishRouteDecision (decision)));
			ReportControl (_controlReady);
			NotifyPropertyChanged ("fetchLivePauseGuardEnabled", new DriverEntityValue (prior), new DriverEntityValue (LivePauseGuardEnabled));
			}

		if (_current != null && _current._code == code && _current._pin == pin && _current._target == id && !_current._stop.IsCancellationRequested)
			{
			if (changed)
				{
				StartRoomObservation (_current);
				}

			return;
			}

		Reset ();
		_commandHistory.Clear ();
		RestoreIncident (id);
		var session = new Session (code, pin, id);
		_current = session;
		_ = Task.Run (() => RunAsync (session));
		_ = Task.Run (() => MonitorPresenceAsync (session));
		StartRoomObservation (session);
		}

	private void PublishRouteDecision (string decision)
		{
		if (Disposed)
			{
			return;
			}

		var previous = _routeDecision;
		_routeDecision = decision;
		if (previous != decision)
			{
			NotifyPropertyChanged ("fetchLivePauseDecision", new DriverEntityValue (previous), new DriverEntityValue (decision));
			}
		}

	private FetchPauseRouteSettings? ReadLivePauseSettings (IDictionary<string, DriverEntityValue?> values,
		IDictionary<string, string> errors)
		{
		FetchPauseRouteSettings? old = _requested?.Guard;
		const string ENABLED_KEY = "EnableLivePauseRoutingGuard";
		bool enabled = old != null;
		if (values.TryGetValue (ENABLED_KEY, out DriverEntityValue? toggle) &&
			(!toggle.HasValue || !toggle.Value.TryGetValue (out enabled)))
			{
			errors[ENABLED_KEY] = "Select whether to enable the live TV pause workaround.";
			}

		if (!enabled)
			{
			return null;
			}

		string Text (string key, string fallback) => values.TryGetValue (key, out DriverEntityValue? value) && value.HasValue &&
			value.Value.TryGetValue (out string text) ? text ?? "" : fallback;
		const string DEVICE_KEY = "HomeFetchDeviceId";
		const string SOURCE_KEY = "HomeFetchSourceId";
		const string HOST_KEY = "ProcessorSshHost";
		const string USER_KEY = "ProcessorSshUserName";
		const string PASSWORD_KEY = "ProcessorSshPassword";
		const string FINGERPRINT_KEY = "ProcessorSshFingerprint";
		string number = Text (DEVICE_KEY, old?.DeviceId.ToString () ?? "").Trim ();
		string sourceText = Text (SOURCE_KEY, old?.SourceId?.ToString () ?? "").Trim ();
		string host = Text (HOST_KEY, old?.Host ?? "").Trim ();
		string user = Text (USER_KEY, old?.User ?? "").Trim ();
		string password = Text (PASSWORD_KEY, old?.Password ?? "");
		string fingerprint = Text (FINGERPRINT_KEY, old?.Fingerprint ?? "").Trim ();
		if (fingerprint.StartsWith ("SHA256:", StringComparison.OrdinalIgnoreCase))
			{
			fingerprint = fingerprint[7..];
			}

		fingerprint = fingerprint.TrimEnd ('=');
		if (!int.TryParse (number, out int deviceId) || deviceId <= 0)
			{
			errors[DEVICE_KEY] = "Enter the Home device ID of this Fetch driver.";
			}

		int? sourceId = null;
		if (sourceText.Length != 0)
			{
			if (int.TryParse (sourceText, out int source) && source > 0)
				{
				sourceId = source;
				}
			else
				{
				errors[SOURCE_KEY] = "Enter the Home media source ID for this Fetch driver.";
				}
			}

		if (host.Length != 0 && Uri.CheckHostName (host) == UriHostNameType.Unknown)
			{
			errors[HOST_KEY] = "Enter the processor IP address or host name.";
			}

		if (user.Length == 0)
			{
			errors[USER_KEY] = "Enter the processor SSH user name.";
			}

		if (password.Length == 0)
			{
			errors[PASSWORD_KEY] = "Enter the processor SSH password.";
			}

		try
			{
			if (fingerprint.Length != 43 || Convert.FromBase64String (fingerprint + "=").Length != 32)
				{
				errors[FINGERPRINT_KEY] = "Enter a verified SHA-256 host key fingerprint.";
				}
			}
		catch (FormatException)
			{
			errors[FINGERPRINT_KEY] = "Enter a verified SHA-256 host key fingerprint.";
			}

		return errors.Count == 0 ? new FetchPauseRouteSettings (deviceId, sourceId, host, user, password, fingerprint) : null;
		}

	internal static Terminal? Resolve (IEnumerable<Terminal> boxes, string input)
		{
		Terminal exact = boxes.FirstOrDefault (t => t.Id == input);
		if (exact != null)
			{
			return exact;
			}

		Terminal[] matches = [.. boxes.Where (t => string.Equals (t.Name, input, StringComparison.OrdinalIgnoreCase)).Take (2)];
		return matches.Length == 1 ? matches[0] : null;
		}

	// A service restart never replays a key or changes power, channel or routing.
	[EntityCommand (Id = "fetchReconnect")]
	public void Reconnect () => _loop.Post (() =>
		{
			if (Disposed || _current is not Session s || s._active?._link is not { Closed: false })
				{
				return;
				}

			if (CanControl (s))
				{
				s._retry.Request ();
				}

			LoseControl (s, "Reconnect requested");
		});

	private void SetReady (bool ready)
		{
		if (Disposed)
			{
			return;
			}

		bool prior = _lastReady;
		if (prior == ready)
			{
			return;
			}

		_lastReady = ready;
		NotifyPropertyChanged ("readyIndicator:isReady", new DriverEntityValue (prior), new DriverEntityValue (ready));
		}

	private void UpdateStatus (Session session, string message)
		{
		if (session != _current || Disposed || _status == message)
			{
			return;
			}

		string previous = _status;
		_status = message;
		NotifyPropertyChanged ("fetchStatus", new DriverEntityValue (previous), new DriverEntityValue (message));
		}

	private readonly HomeMediaAvailability.MediaAvailability _readiness;
	private volatile bool _lastOnline;
	private volatile bool _lastReady;
	private PowerState? _lastPower;
	private readonly PlaybackFeedback _feedback = new ();

	private void NotifyPlayback (PlaybackStatus? previous)
		{
		PlaybackStatus? next = _feedback.Published;
		if (_published.Playback != next || _published.Power != _lastPower)
			{
			_published = new (_lastPower, next);
			}

		if (!Disposed && previous != next)
			{
			NotifyPropertyChanged ("mediaPlayback:status", CreateValueForObject (previous), CreateValueForObject (next));
			}
		}

	private void InvalidatePlaybackRoute ()
		{
		PlaybackStatus? previous = _feedback.Published;
		_resume.Reset ();
		_feedback.Invalidate ();
		NotifyPlayback (previous);
		}

	private void Publish (Session? sender, BoxState next, string message, bool fromCloud = true)
		{
		if (sender != _current || Disposed)
			{
			return;
			}

		BoxState old = _state;
		var prior = _status;
		_state = next;
		_status = message;
		var previousOnline = _lastOnline;
		PowerState? previousPower = _lastPower;
		_lastOnline = next.Online || (!fromCloud && sender != null && ReferenceEquals (next, sender._lastCloudState));
		_lastPower = AsPower (next) ?? (_lastOnline ? previousPower : null);
		if (fromCloud && next.Online && sender != null)
			{
			if (_incident.Open)
				{
				SetIncident (_incident.Recovered (DateTime.UtcNow));
				}

			var previousAddress = sender._lastCloudAddress;
			sender._lastCloudState = next;
			if (FetchLanPresence.ParseReceiverAddress (next.Address) is { } address)
				{
				sender._lastCloudAddress = address.ToString ();
				}

			if (sender._cloudLostAt is DateTime lost)
				{
				long recovered = sender._clock.ElapsedMilliseconds;
				sender._retry.Recovered (recovered);
				SetTimeline (sender._timeline.End (recovered));
				_log.Warning ("Fetch control restored after " + (int)(DateTime.UtcNow - lost).TotalSeconds + " seconds.");
				}

			if (sender._cloudLostAt != null || previousAddress != sender._lastCloudAddress)
				{
				sender.SignalPresence ();
				}

			sender._cloudLostAt = null;
			}

		if (previousOnline != _lastOnline)
			{
			NotifyPropertyChanged ("onlineIndicator:isOnline", new DriverEntityValue (previousOnline), new DriverEntityValue (_lastOnline));
			}
		// A LAN-only observation cannot establish control or shorten the grace period.
		if (fromCloud || !_lastOnline)
			{
			SetControlReady (fromCloud && _lastOnline && sender != null && CanControl (sender));
			_readiness.SetNow (_controlReady);
			}

		if (previousPower != _lastPower)
			{
			_published = new (_lastPower, _feedback.Published);
			}

		if (previousPower != _lastPower)
			{
			NotifyPropertyChanged ("devicePower:state", CreateValueForObject (previousPower), CreateValueForObject (_lastPower));
			}

		PlaybackStatus? previousPlayback = _feedback.Published;
		_feedback.Report (StatusOf (next), previousOnline && old.Standby == true && fromCloud);
		if (!fromCloud || !next.Online || next.Standby == true)
			{
			_resume.Reset ();
			}
		else
			{
			_resume.Report (next.Playback == "PLAYING", next.Playback == "PAUSED", MediaIdentity (next));
			}

		if (sender != null && sender._routeChanged.CurrentCount == 0 &&
			(old.Online != next.Online || old.Standby != next.Standby || old.Playback != next.Playback ||
			(_resume.Enabled && MediaIdentity (old) != MediaIdentity (next))))
			{
			_ = sender._routeChanged.Release ();
			}

		NotifyPlayback (previousPlayback);
		void Change (string key, string a, string b)
			{
			if (a != b)
				{
				NotifyPropertyChanged (key, new DriverEntityValue (a), new DriverEntityValue (b));
				}
			}

		Change ("mediaChannel:current", NumberOf (old), NumberOf (next));
		Change ("mediaChannel:name", old.ActiveChannel?.Name ?? "", next.ActiveChannel?.Name ?? "");
		Change ("fetchTitle", old.Title, next.Title);
		Change ("fetchPlayback", old.Playback, next.Playback);
		Change ("fetchModel", old.Model, next.Model);
		Change ("fetchStatus", prior, message);
		}

	private void Reset ()
		{
		Session? previous = _current;
		_current = null;
		StopRoomObservation ();
		_readiness.Cancel ();
		previous?._stop.Cancel ();
		Publish (null, new BoxState (), "Not configured");
		}

	public override void Dispose ()
		{
		if (Interlocked.Exchange (ref _closed, 1) != 0)
			{
			return;
			}

		_loop.Post (() =>
		{
			ReportControl (true);
			Reset ();
		});
		base.Dispose ();
		}
	}