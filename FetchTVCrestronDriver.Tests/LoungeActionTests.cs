// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Reflection;

using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using FetchTVClient;

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class LoungeActionTests
	{
	[Test]
	public void OneShotActionsAreProgrammable ()
		{
		MethodInfo[] methods = typeof (Receiver).GetMethods ();
		foreach (string key in "Guide ChannelUp ChannelDown Play Pause Stop Record Rewind FastForward Red Green Yellow Blue Search Text".Split (' '))
			{
			MethodInfo m = methods.Single (x => x.GetCustomAttribute<EntityCommandAttribute> ()?.Id == "fetch" + key);
			Assert.That (m.GetCustomAttribute<EntityCommandMetadataAttribute> ()?.Programmable, Is.True, key);
			Assert.That (m.GetParameters (), Is.Empty, key);
			}
		}

	[TestCase (FetchKey.Search, "KEY_SEARCH")]
	[TestCase (FetchKey.Text, "KEY_TEXT")]
	public void MobiKeySpelling (FetchKey key, string name)
		{
		MethodInfo method = typeof (FetchKey).Assembly.GetType ("FetchTVClient.Protocol", true)!
				.GetMethod ("KeyName", BindingFlags.NonPublic | BindingFlags.Static)!;
		Assert.That (method.Invoke (null, [key]), Is.EqualTo (name));
		}
	}