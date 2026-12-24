// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;

namespace FetchTVCrestronDriver;

internal sealed class FetchLanPresence : IDisposable
	{
	private static readonly (int Port, string Path)[] _descriptions =
		 [(49152, "/MediaServer.xml"), (56790, "/dial/dd.xml")];
	internal static readonly TimeSpan _lanEvidenceLifetime = TimeSpan.FromSeconds (25);
	private readonly HttpClient _http = new (new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
		{
		Timeout = TimeSpan.FromSeconds (2),
		MaxResponseContentBufferSize = 65536
		};

	internal async Task<string?> ReadIdentityAsync (string address, CancellationToken token)
		{
		if (ParseReceiverAddress (address) is not { } ip)
			{
			return null;
			}

		foreach ((int port, string? path) in _descriptions)
			{
			try
				{
				using HttpResponseMessage response = await _http.GetAsync (new UriBuilder ("http", ip.ToString (), port, path).Uri, token).ConfigureAwait (false);
				if (response.IsSuccessStatusCode && await ReadIdentityAsync (response.Content).ConfigureAwait (false) is { } identity)
					{
					return identity;
					}
				}
			catch (Exception error) when (!token.IsCancellationRequested &&
				 error is HttpRequestException or OperationCanceledException or XmlException or IOException)
				{
				}
			}

		return null;
		}

	internal static IPAddress? ParseReceiverAddress (string address) =>
		 IPAddress.TryParse (address, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetwork &&
		 !IPAddress.IsLoopback (ip) && !ip.Equals (IPAddress.Any) && ip.GetAddressBytes ()[0] < 224 ? ip : null;

	internal static async Task<bool> RepliesToPingAsync (string address, CancellationToken token)
		{
		if (ParseReceiverAddress (address) is not { } ip)
			{
			return false;
			}

		token.ThrowIfCancellationRequested ();
		try
			{
			using var ping = new Ping ();
			PingReply reply = await ping.SendPingAsync (ip, 1000).ConfigureAwait (false);
			token.ThrowIfCancellationRequested ();
			return reply.Status == IPStatus.Success && ip.Equals (reply.Address);
			}
		catch (Exception error) when (!token.IsCancellationRequested &&
			 error is PingException or SocketException or UnauthorizedAccessException or System.Security.SecurityException
				  or InvalidOperationException or NotSupportedException)
			{
			return false;
			}
		}

	internal static async Task<string?> ReadIdentityAsync (HttpContent content)
		{
		// Let XML detect the encoding. The processor's HTTP stack treats the
		// quotes around an HTTP charset such as "utf-8" as part of the name.
		using Stream stream = await content.ReadAsStreamAsync ().ConfigureAwait (false);
		using var reader = XmlReader.Create (stream, ReaderSettings ());
		return ReadIdentity (reader);
		}

	internal static string? ReadIdentity (string description)
		{
		using var reader = XmlReader.Create (new StringReader (description), ReaderSettings ());
		return ReadIdentity (reader);
		}

	private static XmlReaderSettings ReaderSettings () =>
		 new ()
			 {
			 DtdProcessing = DtdProcessing.Prohibit,
			 XmlResolver = null,
			 MaxCharactersInDocument = 65536
			 };

	private static string? ReadIdentity (XmlReader reader)
		{
		XElement root = XDocument.Load (reader).Root;
		XElement? device = root?.Elements ().FirstOrDefault (element => element.Name.LocalName == "device");
		string? Field (string name) => device?.Elements ().FirstOrDefault (element => element.Name.LocalName == name)?.Value.Trim ();
		string? maker = Field ("manufacturer");
		string? model = Field ("modelName");
		string? id = Field ("UDN");
		bool fetch = maker?.StartsWith ("Fetch Technologies", StringComparison.OrdinalIgnoreCase) == true ||
			 (string.Equals (maker, "Hybroad", StringComparison.OrdinalIgnoreCase) && model is "M681T" or "H626T");
		return fetch && id?.StartsWith ("uuid:", StringComparison.OrdinalIgnoreCase) == true && id.Length > 5 ? id : null;
		}

	internal static bool KeepOnline (TimeSpan outage, TimeSpan? sinceVerifiedLan) =>
		 outage < TimeSpan.FromSeconds (35) || (sinceVerifiedLan is { } age && age < _lanEvidenceLifetime);

	public void Dispose () => _http.Dispose ();
	}