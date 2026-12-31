// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public sealed class RecoveryTimelineTests
	{
	[Test]
	public void OnlyOneLanMarkerPerOutageAndNoIdleActivity ()
		{
		var trace = new RecoveryTimeline ();
		trace.Mark (9, "Connect");
		Assert.That (trace.Returned (11), Is.False);
		trace.Begin (100);
		trace.Mark (101, "Wait");
		Assert.That (trace.Returned (135), Is.True);
		Assert.That (trace.Returned (145), Is.False);
		trace.Mark (146, "Connect");
		Assert.That (trace.End (190), Is.EqualTo ("1:Wait,35:LAN,46:Connect,90:Ready"));
		Assert.That (trace.End (192), Is.Empty);
		trace.Begin (500);
		Assert.That (trace.End (505), Is.EqualTo ("5:Ready"));
		}

	[Test]
	public void LongOutagesKeepOnlyTheTail ()
		{
		var trace = new RecoveryTimeline ();
		trace.Begin (0);
		for (int i = 0; i < 500; ++i)
			{
			trace.Mark (i, "Wait");
			}

		string result = trace.End (500);
		Assert.That (result.Split (',').Length, Is.EqualTo (48));
		Assert.That (result, Does.EndWith ("500:Ready"));
		}

	[Test]
	public void LostReplySurvivesRetriesAndIsVisibleBeforeRecovery ()
		{
		var trace = new RecoveryTimeline ();
		trace.Before (5, "Open");
		trace.Report (100, 102);
		trace.Before (18100, "ProbeDue");
		trace.Before (18101, "Queued");
		trace.Before (18105, "Tick");
		trace.Refresh (18106, 25606, "NoReply");
		trace.Before (28100, "Timeout");
		trace.Begin (28100);
		const string EXPECTED = "-28000:Received,-27998:Accepted,-10000:ProbeDue,-9999:Queued,-9995:Tick,-9994:Refresh,-2494:NoReply,0:Timeout";
		Assert.That (trace.Snapshot (), Is.EqualTo (EXPECTED));
		for (int i = 1; i < 500; ++i)
			{
			trace.Mark (28100 + i, "Wait");
			}

		string result = trace.End (29000);
		Assert.That (result, Does.StartWith (EXPECTED + ","));
		Assert.That (result.Split (',').Length, Is.EqualTo (48));
		Assert.That (result, Does.EndWith ("900:Ready"));
		}

	[Test]
	public void FreshReportReplacesEarlierProbeAndPreviousFailure ()
		{
		var trace = new RecoveryTimeline ();
		trace.Before (100, "Open");
		trace.Before (12100, "Timeout");
		trace.Begin (12100);
		Assert.That (trace.Snapshot (), Is.EqualTo ("-12000:Open,0:Timeout"));
		_ = trace.End (13000);
		trace.Report (13000, 13001);
		trace.Refresh (31001, 38501, "NoReply");
		trace.Report (39500, 39510);
		trace.Refresh (31001, 39511, "Reply");
		trace.Before (67500, "Timeout");
		trace.Begin (67500);
		Assert.That (trace.End (68500), Is.EqualTo ("-28000:Received,-27990:Accepted,0:Timeout,1000:Ready"));
		}

	[Test]
	public void DelayedTimerRetainsMissedProbeDeadlineWithoutInventingARequest ()
		{
		var start = new DateTime (2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
		var link = new ControlLink (start);
		Assert.That (link.ProbeDue, Is.Null);
		Assert.That (link.Accept (start, start), Is.True);
		Assert.That (link.ProbeDue, Is.EqualTo (start.AddSeconds (18)));
		Assert.That (link.Tick (start.AddSeconds (29)), Is.EqualTo (ControlLink.Step.Suspend));
		Assert.That (link.ProbeDue, Is.Null);
		Assert.That (link.Tick (start.AddSeconds (65)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[Test]
	public void RetryProbesDoNotReplaceOriginalCause ()
		{
		var trace = new RecoveryTimeline ();
		trace.Before (5, "Open");
		trace.Before (12005, "Timeout");
		trace.Begin (12005);
		trace.Before (13000, "Open");
		trace.Mark (16005, "Probe");
		trace.Refresh (16005, 23505, "NoReply");
		trace.Mark (24005, "Timeout");
		Assert.That (trace.End (30005), Is.EqualTo ("-12000:Open,0:Timeout,4000:Probe,11500:NoReply,12000:Timeout,18000:Ready"));
		}
	}