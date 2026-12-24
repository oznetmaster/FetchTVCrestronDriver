// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

namespace FetchTVCrestronDriver;

internal sealed class FetchLanBinding
	{
	private static readonly TimeSpan _discoveryInterval = TimeSpan.FromSeconds (20);
	private string _cloudAddress = "";
	private string? _identity;
	private string? _mac;
	private DateTime _nextDiscovery;

	internal string Address
		{
		get;
		private set;
		} = "";

	internal string? Evidence
		{
		get;
		private set;
		}

	internal DateTime? LastSeenAt
		{
		get;
		private set;
		}

	internal bool VerifiedNow
		{
		get;
		private set;
		}

	internal bool NeedsIdentity => _mac == null;

	internal void UseCloudAddress (string address)
		{
		if (_cloudAddress == address)
			{
			return;
			}

		_cloudAddress = address;
		if (Address == address)
			{
			return;
			}

		Address = address;
		_identity = null;
		_mac = null;
		_nextDiscovery = default;
		ClearEvidence ();
		}

	internal bool Observe (string? observedId, string? observedMac, bool pingReplied, bool cloudOnline, DateTime now)
		{
		VerifiedNow = false;
		bool identifiedByMac = _mac != null && Same (_mac, observedMac);
		if ((_mac != null && observedMac != null && !identifiedByMac) ||
			 (_identity != null && observedId != null && !Same (_identity, observedId) && !identifiedByMac))
			{
			ClearEvidence ();
			return false;
			}

		bool identifiedByDescription = _identity != null && Same (_identity, observedId);
		bool canLearn = cloudOnline && Address == _cloudAddress;
		if (canLearn)
			{
			_identity ??= observedId;
			if (pingReplied || observedId != null)
				{
				_mac ??= observedMac;
				}
			}

		string? observation = identifiedByDescription || ((canLearn || identifiedByMac) && observedId != null) ? "Fetch LAN service" :
				pingReplied && (canLearn || identifiedByMac || (_mac == null && Address == _cloudAddress)) ? "ping" : null;
		if (observation == null)
			{
			return false;
			}
		// A reply at an old IP alone cannot identify this receiver.
		VerifiedNow = identifiedByDescription || (identifiedByMac && (pingReplied || observedId != null));
		Evidence = observation;
		LastSeenAt = now;
		return true;
		}

	internal async Task<bool> RediscoverAsync (DateTime now, Func<string, string, CancellationToken, Task<string?>> find,
		  CancellationToken token)
		{
		if (_mac is not { } knownMac || now < _nextDiscovery)
			{
			return false;
			}

		_nextDiscovery = now + _discoveryInterval;
		string? candidate = await find (Address, knownMac, token).ConfigureAwait (false);
		if (candidate == null)
			{
			return false;
			}

		Address = candidate;
		Evidence = "ping, verified MAC";
		LastSeenAt = now;
		return true;
		}

	private void ClearEvidence ()
		{
		VerifiedNow = false;
		Evidence = null;
		LastSeenAt = null;
		}

	private static bool Same (string first, string? second) =>
		 string.Equals (first, second, StringComparison.OrdinalIgnoreCase);
	}