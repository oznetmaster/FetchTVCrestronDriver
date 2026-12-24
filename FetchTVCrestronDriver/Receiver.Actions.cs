// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

// Programmable, one-shot equivalents of the standard media functions.
// Use the native handlers so Play/Pause retain the route and state guards.
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	[EntityCommand (Id = "fetchGuide", FriendlyName = "Fetch Guide")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformGuide () => MediaMenuButtonGuide (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchChannelUp", FriendlyName = "Fetch Channel Up")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformChannelUp () => ChannelUp (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchChannelDown", FriendlyName = "Fetch Channel Down")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformChannelDown () => ChannelDown (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchPlay", FriendlyName = "Fetch Play")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformPlay () => MediaPlaybackPlay (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchPause", FriendlyName = "Fetch Pause")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformPause () => MediaPlaybackPause (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchStop", FriendlyName = "Fetch Stop")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformStop () => MediaPlaybackStop (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchRecord", FriendlyName = "Fetch Record")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformRecord () => MediaPlaybackRecord (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchRewind", FriendlyName = "Fetch Rewind")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformRewind () => MediaPlaybackReverseScan (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchFastForward", FriendlyName = "Fetch Fast Forward")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformFastForward () => MediaPlaybackForwardScan (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchRed", FriendlyName = "Fetch Red")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformRed () => MediaMenuButtonColorButtonRed (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchGreen", FriendlyName = "Fetch Green")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformGreen () => MediaMenuButtonColorButtonGreen (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchYellow", FriendlyName = "Fetch Yellow")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformYellow () => MediaMenuButtonColorButtonYellow (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchBlue", FriendlyName = "Fetch Blue")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformBlue () => MediaMenuButtonColorButtonBlue (CommandFunction.Pulse);

	[EntityCommand (Id = "fetchSearch", FriendlyName = "Fetch Search")]
	[EntityCommandMetadata (Programmable = true)]
	public void PerformSearch () => Press (CommandFunction.Pulse, FetchKey.Search);
	}