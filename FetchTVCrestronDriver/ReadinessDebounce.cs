// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	private readonly HomePlaybackProtection.ControlAvailability _panelControls = new ();

	private void ReportControl (bool value) => _panelControls.Update (Disposed ? 0 : _routeGuard?.Settings.SourceId ?? 0, value);

	private volatile bool _controlReady;

	[EntityProperty (Id = "fetchControlReady")]
	public bool ControlReady => _controlReady;

	private void SetControlReady (bool value)
		{
		var prior = _controlReady;
		if (prior == value)
			{
			return;
			}

		_controlReady = value;
		ReportControl (value);
		NotifyPropertyChanged ("fetchControlReady", new DriverEntityValue (prior), new DriverEntityValue (value));
		}

	private void SetProtection (bool enabled) => _readiness.Enable (enabled);

	private void ConfirmReceiver () => _readiness.ConfirmPresence (FetchLanPresence._lanEvidenceLifetime);
	}