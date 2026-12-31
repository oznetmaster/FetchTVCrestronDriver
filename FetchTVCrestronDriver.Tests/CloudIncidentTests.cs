// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Net.Http;
using System.Reflection;

using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class CloudIncidentTests
	{
	private static readonly DateTime _start = new (2026, 12, 24, 15, 45, 37, DateTimeKind.Utc);

	[Test]
	public void InitialConnectionAndHealthyReportsDoNotCreateIncidents ()
		{
		CloudIncident empty = CloudIncident._empty;
		Assert.That (empty.Connecting ().Recovered (_start), Is.SameAs (empty));
		Assert.That (empty.Seconds, Is.EqualTo (-1));
		Assert.That (empty.FailureUtc, Is.Empty);
		Assert.That (empty.RecoveryUtc, Is.Empty);
		}

	[Test]
	public void CountActualAttemptsAndPreserveFirstFault ()
		{
		CloudIncident incident = CloudIncident._empty.Failed (_start, CloudFault.ReceiverReplyTimeout)
			.Connecting ().Failed (_start.AddSeconds (10), CloudFault.LoginTransport)
			.Connecting ().Recovered (_start.AddSeconds (21.8));
		Assert.That (incident.Attempts, Is.EqualTo (2));
		Assert.That (incident.Cause, Is.EqualTo (CloudFault.ReceiverReplyTimeout));
		Assert.That (incident.LastError, Is.EqualTo (CloudFault.LoginTransport));
		Assert.That (incident.Seconds, Is.EqualTo (21));
		Assert.That (incident.Connecting ().Recovered (_start.AddMinutes (5)), Is.SameAs (incident));
		CloudIncident next = incident.Failed (_start.AddHours (1), CloudFault.CommandInterrupted);
		Assert.That (next.Attempts, Is.Zero);
		Assert.That (next.RecoveryUtc, Is.Empty);
		Assert.That (next.Cause, Is.EqualTo (CloudFault.CommandInterrupted));
		}

	[Test]
	public void ClosingFeedbackDoesNotHideAnObservedSocketError ()
		{
		CloudIncident incident = CloudIncident._empty.Failed (_start, CloudFault.FeedbackLost)
			.Failed (_start.AddMilliseconds (12), CloudIncident.Classify (new IOException ("Messaging closed."), false));
		Assert.That (incident.Start, Is.EqualTo (_start));
		Assert.That (incident.Cause, Is.EqualTo (CloudFault.SocketClosed));
		}

	[Test]
	public void PersistOpenAndCompletedIncidentsPerInstanceAndReceiver ()
		{
		string path = Path.Combine (Path.GetTempPath (), Guid.NewGuid ().ToString ("N"));
		CloudIncidentStore Store (string driver = "one", string target = "Mini") => new (path, driver, target);
		try
			{
			CloudIncident original = CloudIncident._empty.Failed (_start, CloudFault.FirstReportTimeout).Connecting ();
			Store ().Save (original);
			Assert.That (Store ().Read (), Is.EqualTo (original));
			Assert.That (Store ("two").Read (), Is.EqualTo (CloudIncident._empty));
			Assert.That (Store ("one", "Mighty").Read (), Is.EqualTo (CloudIncident._empty));
			CloudIncident complete = Store ().Read ().Connecting ().Failed (_start, CloudIncident.Classify (new HttpRequestException ("sensitive"), true))
				.Recovered (_start.AddMinutes (3));
			Store ().Save (complete);
			Assert.That (Store ().Read (), Is.EqualTo (complete));
			Assert.That (complete.Seconds, Is.EqualTo (180));
			string file = Directory.GetFiles (path).Single ();
			Assert.That (File.ReadAllText (file), Does.Not.Contain ("sensitive").And.Not.Contain ("Mini"));
			File.WriteAllText (file, "truncated");
			_ = Assert.Throws<InvalidDataException> (() => Store ().Read ());
			}
		finally
			{
			if (Directory.Exists (path))
				{
				Directory.Delete (path, true);
				}
			}
		}

	[Test]
	public void HistoryOnlyRetainsTheLastEightCompletions ()
		{
		CloudIncident[] history = [];
		for (int i = 0; i < 10; i++)
			{
			CloudIncident current = CloudIncident._empty.Failed (_start.AddMinutes (i), CloudFault.ReceiverReplyTimeout).Connecting ();
			Assert.That (CloudIncidentStore.Remember (history, current), Is.SameAs (history));
			CloudIncident closed = current.Recovered (current.Start.AddSeconds (3));
			history = CloudIncidentStore.Remember (history, closed);
			Assert.That (CloudIncidentStore.Remember (history, closed), Is.SameAs (history));
			}

		Assert.That (history.Length, Is.EqualTo (8));
		Assert.That (history[0].Start, Is.EqualTo (_start.AddMinutes (9)));
		Assert.That (history[7].Start, Is.EqualTo (_start.AddMinutes (2)));
		}

	[Test]
	public void UpgradeSeedsOnceAndKeepsPerReceiverHistoryAcrossTheNextLoss ()
		{
		string path = Path.Combine (Path.GetTempPath (), Guid.NewGuid ().ToString ("N"));
		try
			{
			var store = new CloudIncidentStore (path, "one", "Mini");
			CloudIncident loss = CloudIncident._empty.Failed (_start, CloudFault.ReceiverReplyTimeout).Connecting ();
			CloudIncident prior = loss.Recovered (_start.AddSeconds (5));
			store.Save (prior);
			CloudIncident[] history = CloudIncidentStore.Remember (store.ReadHistory (), store.Read ());
			store.SaveHistory (history);
			store.Save (loss);
			var restored = new CloudIncidentStore (path, "one", "Mini");
			Assert.That (restored.ReadHistory (), Is.EqualTo ([prior]));
			Assert.That (restored.Read ().Open, Is.True);
			Assert.That (new CloudIncidentStore (path, "two", "Mini").ReadHistory (), Is.Empty);
			Assert.That (new CloudIncidentStore (path, "one", "Other").ReadHistory (), Is.Empty);
			Assert.That (CloudIncidentStore.FormatHistory (history), Is.EqualTo (
				prior.FailureUtc + "|ReceiverReplyTimeout|1|" + prior.RecoveryUtc + "|ReceiverReplyTimeout"));
			string file = Directory.GetFiles (path, "*.history").Single ();
			foreach (string bad in new[] { "broken", CloudIncidentStore.FormatHistory ([loss]), new string ('x', 2049),
				CloudIncidentStore.FormatHistory ([.. Enumerable.Repeat (prior, 9)]) })
				{
				File.WriteAllText (file, bad);
				_ = Assert.Throws<InvalidDataException> (() => restored.ReadHistory ());
				Assert.That (restored.Read (), Is.EqualTo (loss));
				}
			}
		finally
			{
			if (Directory.Exists (path))
				{
				Directory.Delete (path, true);
				}
			}
		}

	[Test]
	public void OnlySafeCategoriesAreReported ()
		{
		Assert.That (CloudIncident.Classify (new IOException ("private"), true), Is.EqualTo (CloudFault.MessagingOpen));
		Assert.That (CloudIncident.Classify (new TaskCanceledException (), false), Is.EqualTo (CloudFault.MessagingTimeout));
		Assert.That (CloudIncident.Classify (new TaskCanceledException (), true), Is.EqualTo (CloudFault.ConnectionTimeout));
		Assert.That (CloudIncident.Classify (new Exception ("private"), false), Is.EqualTo (CloudFault.ConnectionInterrupted));
		}

	[Test]
	public void DiagnosticsAreReadOnly ()
		{
		string[] ids = ["fetchLastFailureUtc", "fetchLastFailureCause", "fetchReconnectAttempts", "fetchLastReconnectError", "fetchLastRecoveryUtc", "fetchLastRecoverySeconds", "fetchIncidentHistory", "fetchCommandHistory"];
		foreach (var id in ids)
			{
			PropertyInfo property = typeof (Receiver).GetProperties ().Single (p => p.GetCustomAttribute<EntityPropertyAttribute> ()?.Id == id);
			Assert.That (property.CanWrite, Is.False);
			}
		}
	}