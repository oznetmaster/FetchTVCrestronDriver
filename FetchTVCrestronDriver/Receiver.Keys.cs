// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	// Mobi accepts one press per message. The release half of a high/low pair is silent.
	private void Press (CommandFunction action, FetchKey key)
		{
		if (action is CommandFunction.High or CommandFunction.Pulse)
			{
			if (key is FetchKey.Stop or FetchKey.PlayPause or FetchKey.Rewind or FetchKey.FastForward)
				{
				_resume.Cancel ();
				}

			Queue (key.ToString (), (r, ct) => r.PressAsync (key, ct));
			}
		}

	private void SetPlaybackPaused (CommandFunction action, bool paused)
		{
		if (action is CommandFunction.High or CommandFunction.Pulse)
			{
			FetchPauseRouteGuard? guard = _routeGuard;
			Func<CancellationToken, Task<bool>>? snapshot = paused ? guard?.CapturePause () : null;
			_ = QueueAsync (paused ? "Pause" : "Play", async (remote, token, entry) =>
				{
					async Task<bool> CheckRouteAsync (CancellationToken ct)
						{
						bool allowed = snapshot != null && ReferenceEquals (guard, _routeGuard) &&
							await snapshot (ct).ConfigureAwait (false);
						if (!allowed)
							{
							_loop.Post (entry.RouteDenied);
							}

						return allowed;
						}

					long ticket = 0;
					if (paused)
						{
						ticket = await _resume.BeforePauseAsync (token).ConfigureAwait (false);
						}
					else
						{
						_resume.Cancel ();
						}

					bool completed = false;
					try
						{
						await remote.SetPlaybackPausedAsync (paused, guard == null && _routeGuard == null ? null : CheckRouteAsync, token).ConfigureAwait (false);
						completed = true;
						}
					finally
						{
						_resume.CompletePause (ticket, completed);
						}
				});
			}
		}

	[EntityCommand (Id = "menuButton:up")]
	public void MenuButtonUp ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Up);

	[EntityCommand (Id = "menuButton:down")]
	public void MenuButtonDown ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Down);

	[EntityCommand (Id = "menuButton:left")]
	public void MenuButtonLeft ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Left);

	[EntityCommand (Id = "menuButton:right")]
	public void MenuButtonRight ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Right);

	[EntityCommand (Id = "menuButton:select")]
	public void MenuButtonSelect ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Select);

	[EntityCommand (Id = "menuButton:back")]
	public void MenuButtonBack ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Back);

	[EntityCommand (Id = "menuButton:info")]
	public void MenuButtonInfo ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Info);

	[EntityCommand (Id = "menuButton:menu")]
	public void MenuButtonMenu ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Menu);

	[EntityCommand (Id = "menuButton:exit")]
	public void MenuButtonExit ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Exit);

	[EntityCommand (Id = "mediaMenuButton:guide")]
	public void MediaMenuButtonGuide ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Guide);

	[EntityCommand (Id = "mediaMenuButton:colorButtonRed")]
	public void MediaMenuButtonColorButtonRed ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Red);

	[EntityCommand (Id = "mediaMenuButton:colorButtonGreen")]
	public void MediaMenuButtonColorButtonGreen ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Green);

	[EntityCommand (Id = "mediaMenuButton:colorButtonBlue")]
	public void MediaMenuButtonColorButtonBlue ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Blue);

	[EntityCommand (Id = "mediaMenuButton:colorButtonYellow")]
	public void MediaMenuButtonColorButtonYellow ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Yellow);

	[EntityCommand (Id = "mediaPlayback:play")]
	public void MediaPlaybackPlay ([EntityParameter] CommandFunction action) => SetPlaybackPaused (action, false);

	[EntityCommand (Id = "mediaPlayback:pause")]
	public void MediaPlaybackPause ([EntityParameter] CommandFunction action) => SetPlaybackPaused (action, true);

	[EntityCommand (Id = "mediaPlayback:playPause")]
	public void MediaPlaybackPlayPause ([EntityParameter] CommandFunction action) => Press (action, FetchKey.PlayPause);

	[EntityCommand (Id = "mediaPlayback:stop")]
	public void MediaPlaybackStop ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Stop);

	[EntityCommand (Id = "mediaPlayback:record")]
	public void MediaPlaybackRecord ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Record);

	[EntityCommand (Id = "mediaPlayback:forwardScan")]
	public void MediaPlaybackForwardScan ([EntityParameter] CommandFunction action) => Press (action, FetchKey.FastForward);

	[EntityCommand (Id = "mediaPlayback:reverseScan")]
	public void MediaPlaybackReverseScan ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Rewind);

	[EntityCommand (Id = "numericKeypad:enter")]
	public void NumericKeypadEnter ([EntityParameter] CommandFunction action) => Press (action, FetchKey.Select);

	[EntityCommand (Id = "numericKeypad:number")]
	public void Number ([EntityParameter (RangeMinimum = 0, RangeMaximum = 9)] long value, [EntityParameter] CommandFunction action)
		{
		if (value is < 0 or > 9)
			{
			throw new ArgumentOutOfRangeException (nameof (value));
			}

		if (action != CommandFunction.Low)
			{
			Queue ("Digit", (r, t) => r.DigitsAsync (value.ToString (System.Globalization.CultureInfo.InvariantCulture), t));
			}
		}

	[EntityCommand (Id = "mediaChannel:set")]
	public void SetChannel ([EntityParameter] string value) => Queue ("Tune", (r, t) => r.TuneAsync (value, t));

	[EntityCommand (Id = "mediaChannel:up")]
	public void ChannelUp ([EntityParameter] CommandFunction action)
		{
		if (action != CommandFunction.Low)
			{
			Queue ("ChannelUp", (r, t) => r.StepAsync (true, t));
			}
		}

	[EntityCommand (Id = "mediaChannel:down")]
	public void ChannelDown ([EntityParameter] CommandFunction action)
		{
		if (action != CommandFunction.Low)
			{
			Queue ("ChannelDown", (r, t) => r.StepAsync (false, t));
			}
		}

	[EntityCommand (Id = "devicePower:on")]
	public void PowerOn () => Queue ("PowerOn", (r, t) => r.PowerAsync (true, t));

	[EntityCommand (Id = "devicePower:off")]
	public void PowerOff () => Queue ("PowerOff", (r, t) => r.PowerAsync (false, t));

	[EntityCommand (Id = "fetchText", FriendlyName = "Fetch Text")]
	[EntityCommandMetadata (Programmable = true)]
	public void TextKey () => Press (CommandFunction.Pulse, FetchKey.Text);
	}