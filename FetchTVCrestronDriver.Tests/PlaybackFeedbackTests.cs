// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

using static FetchTVCrestronDriver.Receiver;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class PlaybackFeedbackTests
	{
	[TestCase (PlaybackStatus.Other)]
	[TestCase (PlaybackStatus.Pause)]
	[TestCase (PlaybackStatus.Stop)]
	public void UnsolicitedPlayGetsOneCheckOnlyAfterTwoNewRouteSamples (PlaybackStatus prior)
		{
		var f = new PlaybackFeedback ();
		f.Report (prior);
		var stale = f.Revision;
		f.Report (PlaybackStatus.Play);
		var r = f.Revision;
		Assert.That (f.TakeUnroutedStart (stale, false, true), Is.False);
		Assert.That (f.TakeUnroutedStart (r, false, true), Is.False);
		f.Report (PlaybackStatus.Play);
		Assert.That (f.TakeUnroutedStart (r, false, true), Is.True);
		Assert.That (f.TakeUnroutedStart (r, false, true), Is.False);
		Assert.That (f.StillPlaying (r), Is.True);
		f.Report (PlaybackStatus.Pause);
		Assert.That (f.StillPlaying (r), Is.False);
		}

	[Test]
	public void StartFromKnownStandbyIsDifferentFromInitialAttachment ()
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatus.Play, previouslyInStandby: true);
		Assert.That (f.TakeUnroutedStart (f.Revision, false, true), Is.False);
		Assert.That (f.TakeUnroutedStart (f.Revision, false, true), Is.True);
		}

	[TestCase ("selected")]
	[TestCase ("reconnect")]
	[TestCase ("initial")]
	[TestCase ("lookupFailed")]
	[TestCase ("live")]
	public void DoNotPauseWithoutAnUnambiguousUnroutedStart (string scenario)
		{
		var f = new PlaybackFeedback ();
		if (scenario != "initial")
			{
			f.Report (PlaybackStatus.Stop);
			}

		f.Report (scenario == "live" ? PlaybackStatus.Other : PlaybackStatus.Play);
		Assert.That (f.TakeUnroutedStart (f.Revision, scenario == "selected", scenario != "reconnect"), Is.False);
		if (scenario == "lookupFailed")
			{
			f.Invalidate ();
			}

		for (int i = 0; i < 3; i++)
			{
			Assert.That (f.TakeUnroutedStart (f.Revision, false, true), Is.False);
			}
		}

	[Test]
	public async Task AutomaticPauseNeverAuthorizesLiveTv () =>
		  Assert.That (await Receiver.DeclineLivePause (CancellationToken.None), Is.False);

	[TestCase ("[{}]", false)]
	[TestCase ("[null]", false)]
	[TestCase ("[{\"CurrentAudioSourceId\":0}]", false)]
	[TestCase ("[{\"CurrentAudioSourceId\":0,\"CurrentVideoSourceId\":0}]", true)]
	[TestCase ("[{\"CurrentAudioSourceId\":18,\"CurrentVideoSourceId\":0}]", false)]
	[TestCase ("[{\"CurrentAudioSourceId\":0,\"CurrentVideoSourceId\":18}]", false)]
	[TestCase ("[{\"CurrentAudioSourceId\":0,\"CurrentVideoSourceId\":0},{\"CurrentAudioSourceId\":18,\"CurrentVideoSourceId\":3}]", false)]
	public void AutoPauseRequiresCompleteUnusedRoutes (string response, bool expected) =>
		 Assert.That (FetchPauseRouteGuard.ConfirmedUnused (18, response), Is.EqualTo (expected));

	[TestCase (false)]
	[TestCase (true)]
	public void UnselectedLiveResumeCannotAnnouncePlay (bool pause)
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatusFrom ("LIVE"));
		if (pause)
			{
			f.Report (PlaybackStatusFrom ("PAUSED"));
			}
		// FetchTVClient maps UNPAUSED to PLAYING.
		f.Report (PlaybackStatusFrom ("PLAYING"));
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Other));
		f.Observe (f.Revision, false);
		f.Report (PlaybackStatusFrom ("LIVE"));
		f.Observe (f.Revision, true);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Other));
		}

	[TestCase (0, 0, false)]
	[TestCase (12, 11, false)]
	[TestCase (22, 0, true)]
	[TestCase (0, 22, true)]
	public void SelectOnlyMatchingReceiverInAnyRoom (int video, int audio, bool playing)
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatus.Play);
		(bool Video, bool Routed) = FetchPauseRouteGuard.Selection (22,
				"[{}, {\"CurrentVideoSourceId\":" + video + ",\"CurrentAudioSourceId\":" + audio + "}]");
		f.Observe (f.Revision, Routed);
		Assert.That (Video, Is.EqualTo (video == 22));
		Assert.That (f.Published, Is.EqualTo (playing ? PlaybackStatus.Play : PlaybackStatus.Other));
		}

	[Test]
	public void ReadStartedBeforeResumeCannotReleaseItEvenWhenPreviouslySelected ()
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatus.Play);
		f.Observe (f.Revision, true);
		var pending = f.Revision;
		f.Report (PlaybackStatus.Pause);
		f.Report (PlaybackStatus.Play);
		f.Observe (pending, true);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Other));
		f.Observe (f.Revision, true);
		f.Report (PlaybackStatus.Play);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Play));
		f.Observe (f.Revision, false);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Other));
		f.Observe (f.Revision, true);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Play));
		}

	[Test]
	public void FailedReadOrNewSessionRequiresFreshConfirmation ()
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatus.Play);
		var prior = f.Revision;
		f.Observe (prior, true);
		f.Invalidate ();
		f.Observe (prior, true);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Other));
		f.Observe (f.Revision, true);
		Assert.That (f.Published, Is.EqualTo (PlaybackStatus.Play));
		}

	[TestCase (null)]
	[TestCase (PlaybackStatus.Pause)]
	[TestCase (PlaybackStatus.Stop)]
	[TestCase (PlaybackStatus.Other)]
	[TestCase (PlaybackStatus.ForwardScan)]
	[TestCase (PlaybackStatus.ReverseScan)]
	public void NonPlayCancelsAnyOutstandingStart (PlaybackStatus? status)
		{
		var f = new PlaybackFeedback ();
		f.Report (PlaybackStatus.Play);
		var pending = f.Revision;
		f.Report (status);
		f.Observe (pending, true);
		f.Observe (f.Revision, true);
		Assert.That (f.Published, Is.EqualTo (status));
		}
	}