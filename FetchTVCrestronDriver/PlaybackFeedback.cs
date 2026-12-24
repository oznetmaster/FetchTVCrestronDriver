// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using static FetchTVCrestronDriver.Receiver;
namespace FetchTVCrestronDriver;

internal sealed class PlaybackFeedback () : HomePlaybackProtection.PlaybackGate<PlaybackStatus> (
	 PlaybackStatus.Play, PlaybackStatus.Other)
	{
	}