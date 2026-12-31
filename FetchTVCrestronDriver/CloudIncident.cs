// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Globalization;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace FetchTVCrestronDriver;

// Never persist exception messages, URLs, terminal names or credentials.
internal enum CloudFault
	{
	None,
	ReceiverReplyTimeout,
	FirstReportTimeout,
	FeedbackLost,
	CommandInterrupted,
	SignInRejected,
	TerminalNotFound,
	LoginTransport,
	MessagingOpen,
	ConnectionTimeout,
	SocketClosed,
	SocketError,
	TransportError,
	MessagingTimeout,
	MonitorStopped,
	ConnectionInterrupted
	}

internal sealed record CloudIncident (DateTime Start, CloudFault Cause, int Attempts, DateTime End, CloudFault LastError)
	{
	internal static readonly CloudIncident _empty = new (default, CloudFault.None, 0, default, CloudFault.None);

	internal bool Open => Start != default && End == default;

	internal string FailureUtc => Stamp (Start);

	internal string RecoveryUtc => Stamp (End);

	internal int Seconds => End == default ? -1 : (int)Math.Min (int.MaxValue, (End - Start).TotalSeconds);

	private static string Stamp (DateTime value) =>
		value == default ? "" : value.ToString ("O", CultureInfo.InvariantCulture);

	internal CloudIncident Failed (DateTime now, CloudFault fault)
		{
		if (!Open)
			{
			return new (now, fault, 0, default, fault);
			}

		// MonitorAsync can report empty feedback just before it throws.
		bool clarify = Attempts == 0 && Cause == CloudFault.FeedbackLost &&
			fault is CloudFault.SocketClosed or CloudFault.SocketError or CloudFault.TransportError;
		return this with
			{
			Cause = clarify ? fault : Cause,
			LastError = fault
			};
		}

	internal CloudIncident Connecting () =>
		Open && Attempts < int.MaxValue ? this with
			{
			Attempts = Attempts + 1
			} : this;

	internal CloudIncident Recovered (DateTime now) =>
		Open ? this with
			{
			End = now < Start ? Start : now
			} : this;

	internal static CloudFault Classify (Exception error, bool connecting) => error switch
		{
			OperationCanceledException or TimeoutException => connecting ? CloudFault.ConnectionTimeout : CloudFault.MessagingTimeout,
			HttpRequestException => CloudFault.LoginTransport,
			IOException { Message: "Messaging closed." } or EndOfStreamException => CloudFault.SocketClosed,
			WebSocketException => CloudFault.SocketError,
			IOException => connecting ? CloudFault.MessagingOpen : CloudFault.TransportError,
			_ => CloudFault.ConnectionInterrupted
			};
	}

// The receiver owns state. File I/O for updates runs in order on a separate queue.
internal sealed class CloudIncidentStore
	{
	private readonly string _file;

	internal CloudIncidentStore (string directory, string driver, string target)
		{
		using var sha = SHA256.Create ();
		byte[] key = sha.ComputeHash (Encoding.UTF8.GetBytes (driver + "\n" + target));
		_file = Path.Combine (directory, BitConverter.ToString (key).Replace ("-", "") + ".incident");
		}

	internal CloudIncident Read () => !File.Exists (_file)
			? CloudIncident._empty
			: new FileInfo (_file).Length > 256 ? throw new InvalidDataException () : Decode (File.ReadAllText (_file));

	private static CloudIncident Decode (string text)
		{
		string[] parts = text.Split ('|');
		if (parts.Length != 5 || !DateTime.TryParseExact (parts[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime start)
			|| start.Kind != DateTimeKind.Utc || start == default || !Enum.TryParse (parts[1], out CloudFault cause)
			|| !Enum.IsDefined (typeof (CloudFault), cause) || cause == CloudFault.None
			|| !int.TryParse (parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int attempts)
			|| !Enum.TryParse (parts[4], out CloudFault last) || !Enum.IsDefined (typeof (CloudFault), last) || last == CloudFault.None)
			{
			throw new InvalidDataException ();
			}

		DateTime end = default;
		return parts[3].Length != 0 && (!DateTime.TryParseExact (parts[3], "O", CultureInfo.InvariantCulture,
			DateTimeStyles.RoundtripKind, out end) || end.Kind != DateTimeKind.Utc || end < start)
			? throw new InvalidDataException ()
			: new (start, cause, attempts, end, last);
		}

	internal const int HISTORY_LIMIT = 8;

	private string HistoryFile => Path.ChangeExtension (_file, ".history");

	internal static CloudIncident[] Remember (CloudIncident[] previous, CloudIncident incident) => incident.End == default || previous.Contains (incident) ? previous : [incident, .. previous.Take (HISTORY_LIMIT - 1)];

	internal CloudIncident[] ReadHistory ()
		{
		if (!File.Exists (HistoryFile))
			{
			return [];
			}

		if (new FileInfo (HistoryFile).Length > HISTORY_LIMIT * 256)
			{
			throw new InvalidDataException ();
			}

		string[] lines = File.ReadAllLines (HistoryFile);
		if (lines.Length is 0 or > HISTORY_LIMIT)
			{
			throw new InvalidDataException ();
			}

		CloudIncident[] records = [.. lines.Select (Decode)];
		return records.Any (record => record.Open) ? throw new InvalidDataException () : records;
		}

	private static string Encode (CloudIncident incident) =>
		string.Join ("|", incident.FailureUtc, incident.Cause.ToString (),
			incident.Attempts.ToString (CultureInfo.InvariantCulture), incident.RecoveryUtc, incident.LastError.ToString ());

	internal static string FormatHistory (CloudIncident[] records) => string.Join ("\n", records.Select (Encode));

	internal void Save (CloudIncident incident) => Write (_file, Encode (incident));

	internal void SaveHistory (CloudIncident[] records) => Write (HistoryFile, FormatHistory (records));

	private static void Write (string path, string value)
		{
		_ = Directory.CreateDirectory (Path.GetDirectoryName (path)!);
		string temp = path + ".tmp";
		File.WriteAllText (temp, value);
		if (File.Exists (path))
			{
			File.Replace (temp, path, null);
			}
		else
			{
			File.Move (temp, path);
			}
		}
	}