// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.EntityModel;
using Crestron.DeviceDrivers.SDK;
using Crestron.DeviceDrivers.SDK.EntityModel;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

[assembly: DriverAssemblyEntryPoint (typeof (FetchTVCrestronDriver.EntryPoint))]

namespace FetchTVCrestronDriver;

public sealed class EntryPoint : DriverAssemblyEntryPoint
	{
	public override DriverController CreateDriverControllerInstance (DriverControllerCreationArgs args)
		{
		var resources = DriverImplementationResources.FromCreationArgs (args, typeof (EntryPoint));
		var player = new Receiver (args, resources);
		return new DispatchingDeviceController (new ConfigurableDriverEntity (player.ControllerId, player, player.Configuration), args, null);
		}
	}