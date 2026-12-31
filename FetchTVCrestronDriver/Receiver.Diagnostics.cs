// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	private readonly CommandHistory _commandHistory;
	private volatile string _commandText = "";
	private bool _historyPending;

	[EntityProperty (Id = "fetchCommandHistory")]
	public string RecentCommands => _commandText;

	// Batch transitions posted in the same burst. Keep notifications out of
	// command dispatch, without a polling timer or a disk write per key.
	private void ScheduleCommandHistory ()
		{
		if (_historyPending || Disposed)
			{
			return;
			}

		_historyPending = true;
		_loop.Post (() =>
			{
				_historyPending = false;
				string old = _commandText;
				string text = _commandHistory.ToString ();
				if (!Disposed && old != text)
					{
					_commandText = text;
					NotifyPropertyChanged ("fetchCommandHistory", new DriverEntityValue (old), new DriverEntityValue (text));
					}
			});
		}

	private const string HISTORY_ROOT = "/user/Data/ThirdParty/NeilColvin/FetchTVCrestronDriver";
	private readonly string _driverId;
	private readonly ReceiverLoop _historyWriter;
	private CloudIncidentStore? _historyStore;
	private volatile CloudIncident _incident = CloudIncident._empty;

	private CloudIncident[] _completed = [];
	private volatile string _historyText = "";

	[EntityProperty (Id = "fetchIncidentHistory")]
	public string IncidentHistory => _historyText;

	[EntityProperty (Id = "fetchLastFailureUtc")]
	public string LastFailureUtc => _incident.FailureUtc;

	[EntityProperty (Id = "fetchLastFailureCause")]
	public string LastFailureCause => _incident.Cause.ToString ();

	[EntityProperty (Id = "fetchReconnectAttempts")]
	public int ReconnectAttempts => _incident.Attempts;

	[EntityProperty (Id = "fetchLastReconnectError")]
	public string LastReconnectError => _incident.LastError.ToString ();

	[EntityProperty (Id = "fetchLastRecoveryUtc")]
	public string LastRecoveryUtc => _incident.RecoveryUtc;

	[EntityProperty (Id = "fetchLastRecoverySeconds")]
	public int LastRecoverySeconds => _incident.Seconds;

	private void RestoreIncident (string target)
		{
		_historyStore = null;
		CloudIncident initial = CloudIncident._empty;
		try
			{
			_historyStore = new CloudIncidentStore (HISTORY_ROOT, _driverId, target);
			initial = _historyStore.Read ();
			}
		catch (Exception error)
			{
			StorageFailed (error);
			}

		CloudIncident[] previous = [];
		try
			{
			previous = _historyStore?.ReadHistory () ?? [];
			}
		catch (Exception error)
			{
			StorageFailed (error);
			}

		// Seed from older builds, or recover a completion saved just before a restart.
		_completed = previous;
		SetIncident (initial, false);
		PublishHistory ();
		}

	private void PublishHistory ()
		{
		string text = CloudIncidentStore.FormatHistory (_completed);
		string old = _historyText;
		if (old != text)
			{
			_historyText = text;
			NotifyPropertyChanged ("fetchIncidentHistory", new DriverEntityValue (old), new DriverEntityValue (text));
			}
		}

	private void StorageFailed (Exception error) =>
		_log.Warning ("Fetch diagnostic storage unavailable (" + error.GetType ().Name + ").");

	private void RecordFailure (Session session, CloudFault cause)
		{
		if (_current == session && !Disposed && !session._stop.IsCancellationRequested)
			{
			SetIncident (_incident.Failed (DateTime.UtcNow, cause));
			}
		}

	private void SetIncident (CloudIncident next, bool save = true)
		{
		CloudIncident old = _incident;
		if (old == next && save)
			{
			return;
			}

		_incident = next;
		if (save && _historyStore is { } store)
			{
			_historyWriter.Post (() => store.Save (next));
			}

		CloudIncident[] completed = CloudIncidentStore.Remember (_completed, next);
		if (completed != _completed)
			{
			_completed = completed;
			if (_historyStore is { } history)
				{
				_historyWriter.Post (() => history.SaveHistory (completed));
				}

			PublishHistory ();
			}

		if (old.FailureUtc != next.FailureUtc)
			{
			NotifyPropertyChanged ("fetchLastFailureUtc", new DriverEntityValue (old.FailureUtc), new DriverEntityValue (next.FailureUtc));
			}

		if (old.Cause.ToString () != next.Cause.ToString ())
			{
			NotifyPropertyChanged ("fetchLastFailureCause", new DriverEntityValue (old.Cause.ToString ()), new DriverEntityValue (next.Cause.ToString ()));
			}

		if (old.Attempts != next.Attempts)
			{
			NotifyPropertyChanged ("fetchReconnectAttempts", new DriverEntityValue (old.Attempts), new DriverEntityValue (next.Attempts));
			}

		if (old.LastError.ToString () != next.LastError.ToString ())
			{
			NotifyPropertyChanged ("fetchLastReconnectError", new DriverEntityValue (old.LastError.ToString ()), new DriverEntityValue (next.LastError.ToString ()));
			}

		if (old.RecoveryUtc != next.RecoveryUtc)
			{
			NotifyPropertyChanged ("fetchLastRecoveryUtc", new DriverEntityValue (old.RecoveryUtc), new DriverEntityValue (next.RecoveryUtc));
			}

		if (old.Seconds != next.Seconds)
			{
			NotifyPropertyChanged ("fetchLastRecoverySeconds", new DriverEntityValue (old.Seconds), new DriverEntityValue (next.Seconds));
			}
		}
	}