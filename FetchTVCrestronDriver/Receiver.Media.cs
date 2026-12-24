// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	private const string SOURCE = "fetch";
	private const string HDMI = "hdmiOut";
	private static readonly Content[] _signal = [Content.Audio, Content.StereoAudio, Content.Video];
	private readonly Dictionary<string, Node> _nodes = new () { [SOURCE] = new ("Fetch", _signal), [HDMI] = new ("HDMI Output", _signal) };
	private readonly Dictionary<string, Connector> _connectors = new () { ["hdmiOutConnector"] = new ("HDMI Output", HDMI, _signal) };
	private readonly Dictionary<string, AvailableRoute> _available = new () { [HDMI] = new ([SOURCE], [SOURCE]) };
	private readonly Dictionary<string, ActiveRoute> _active = new () { [HDMI] = new (SOURCE, SOURCE) };

	[EntityProperty (Id = "mediaDevice:nodes")]
	public IDictionary<string, Node> Nodes => _nodes;

	[EntityProperty (Id = "mediaDevice:connectors")]
	public IDictionary<string, Connector> Connectors => _connectors;

	[EntityProperty (Id = "mediaDevice:availableRoutes")]
	public IDictionary<string, AvailableRoute> AvailableRoutes => _available;

	[EntityProperty (Id = "mediaDevice:activeRoutes")]
	public IDictionary<string, ActiveRoute> ActiveRoutes => _active;

	[EntityCommand (Id = "mediaDevice:route")]
	public void Route ([EntityParameter] IDictionary<string, ActiveRoute> routes)
		{
		if (routes is null || routes.Count != 1 || !routes.TryGetValue (HDMI, out ActiveRoute? route) || route is null ||
			 (route.Audio is null && route.Video is null) || (route.Audio is not null && route.Audio != SOURCE) ||
			 (route.Video is not null && route.Video != SOURCE))
			{
			throw new ArgumentException ("The only available route is Fetch to HDMI Output.", nameof (routes));
			}
		}

	[EntityDataType (Id = "crestron:CommandFunction")]
	public enum CommandFunction
		{
		Pulse, High, Low
		}

	[EntityDataType (Id = "devicePower:State")]
	public enum PowerState
		{
		Off, PoweringOn, On, PoweringOff
		}

	[EntityDataType (Id = "mediaPlayback:PlaybackStatus")]
	public enum PlaybackStatus
		{
		NoMedia, Loading, Open, Closing, Play, Pause, Stop, Step, ReverseScan, ForwardScan, ScreenSaver, Other
		}

	[EntityDataType (Id = "mediaDevice:ContentAttribute")]
	public enum Content
		{
		Audio, StereoAudio, Video
		}

	[EntityDataType (Id = "mediaDevice:ConnectorType")]
	public enum ConnectorType
		{
		Hdmi
		}

	[EntityDataType (Id = "mediaDevice:Node")]
	public sealed class Node (string name, ICollection<Content> attributes)
		{
		[EntityProperty]
		public string Name
			{
			get;
			} = name;

		[EntityProperty]
		public ICollection<Content> ContentAttributes
			{
			get;
			} = attributes;
		}

	[EntityDataType (Id = "mediaDevice:Connector")]
	public sealed class Connector (string name, string node, ICollection<Content> attributes)
		{
		[EntityProperty]
		public string Name
			{
			get;
			} = name;

		[EntityProperty]
		public string Node
			{
			get;
			} = node;

		[EntityProperty]
		public string Group => "hdmiOutJack";

		[EntityProperty]
		public ICollection<Content> ContentAttributes
			{
			get;
			} = attributes;

		[EntityProperty]
		public ConnectorType Type => ConnectorType.Hdmi;
		}

	[EntityDataType (Id = "mediaDevice:AvailableRoute")]
	public sealed class AvailableRoute (ICollection<string> audioSources, ICollection<string> videoSources)
		{
		[EntityProperty]
		public ICollection<string> AudioSources
			{
			get;
			} = audioSources;

		[EntityProperty]
		public ICollection<string> VideoSources
			{
			get;
			} = videoSources;

		[EntityProperty]
		public bool PermanentlyActive => true;
		}

	[EntityDataType (Id = "mediaDevice:ActiveRoute")]
	public sealed class ActiveRoute (string? audio, string? video)
		{
		[EntityProperty]
		public string? Audio
			{
			get;
			} = audio;

		[EntityProperty]
		public string? Video
			{
			get;
			} = video;
		}
	}