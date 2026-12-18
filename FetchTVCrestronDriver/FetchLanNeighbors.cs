// Copyright (c) 2026 Neil Colvin.
// Licensed under MIT with Commons Clause. See LICENSE in the repository root.

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace FetchTVCrestronDriver;

internal static class FetchLanNeighbors
{
    internal static string? ReadMac(string address) =>
        FetchLanPresence.ParseReceiverAddress(address) is { } ip && FindLocalNetwork(ip) != null
            ? GetMac(ip, ReadTable()) : null;

    internal static string? GetMac(IPAddress address, IEnumerable<(IPAddress Address, string Mac)> neighbors) =>
        neighbors.Where(entry => entry.Address.Equals(address)).Select(entry => entry.Mac)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray() is [var match] ? match : null;

    internal static async Task<string?> FindAsync(string oldAddress, string mac, CancellationToken token)
    {
        if (FetchLanPresence.ParseReceiverAddress(oldAddress) is not { } seed || FindLocalNetwork(seed) is not { } network)
            return null;

        try
        {
            var cached = Candidates(seed, network, mac);
            if (cached.Length != 0 && await VerifyAsync(cached, mac, token).ConfigureAwait(false) is { } found)
                return found;

            // Stimulate ARP on the same local network only. The UDP datagram carries no command.
            using var udp = new UdpClient(new IPEndPoint(network.Local, 0));
            var targets = ProbeTargets(network.Local, network.Mask, seed);
            for (int i = 0; i < targets.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                try { await udp.SendAsync(Array.Empty<byte>(), 0, new IPEndPoint(targets[i], 9)).ConfigureAwait(false); }
                catch (SocketException) { }
                if (i % 16 == 15) await Task.Delay(45, token).ConfigureAwait(false);
            }
            await Task.Delay(250, token).ConfigureAwait(false);
            return await VerifyAsync(Candidates(seed, network, mac), mac, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is SocketException or PlatformNotSupportedException or
            UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static Task<string?> VerifyAsync(IEnumerable<IPAddress> candidates, string mac, CancellationToken token) =>
        VerifyUniqueAsync(candidates.Select(ip => ip.ToString()), mac, FetchLanPresence.RepliesToPingAsync, ReadMac, token);

    internal static async Task<string?> VerifyUniqueAsync(IEnumerable<string> candidates, string mac,
        Func<string, CancellationToken, Task<bool>> reply, Func<string, string?> readMac, CancellationToken token)
    {
        var addresses = candidates.Distinct().Take(9).ToArray();
        if (addresses.Length > 8) return null;
        string? match = null;
        foreach (string address in addresses)
        {
            if (!await reply(address, token).ConfigureAwait(false) ||
                !string.Equals(mac, readMac(address), StringComparison.OrdinalIgnoreCase)) continue;
            if (match != null) return null;
            match = address;
        }
        return match;
    }

    private static IPAddress[] Candidates(IPAddress seed, (IPAddress Local, uint Mask) network, string mac) =>
        ReadTable().Where(entry => string.Equals(entry.Mac, mac, StringComparison.OrdinalIgnoreCase) &&
            (Number(entry.Address) & network.Mask) == (Number(network.Local) & network.Mask) &&
            !entry.Address.Equals(seed) && !entry.Address.Equals(network.Local))
            .Select(entry => entry.Address).Distinct().ToArray();

    private static (IPAddress Local, uint Mask)? FindLocalNetwork(IPAddress seed)
    {
        try
        {
            foreach (var entry in NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                .Where(entry => entry.Address.AddressFamily == AddressFamily.InterNetwork && entry.IPv4Mask != null)
                .OrderByDescending(entry => Number(entry.IPv4Mask)))
            {
                uint mask = Number(entry.IPv4Mask);
                if (mask != 0 && (Number(entry.Address) & mask) == (Number(seed) & mask))
                    return (entry.Address, mask);
            }
        }
        catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException or
            UnauthorizedAccessException or System.Security.SecurityException) { }
        return null;
    }

    internal static IReadOnlyList<IPAddress> ProbeTargets(IPAddress local, uint mask, IPAddress seed)
    {
        uint localAddress = Number(local), previous = Number(seed);
        uint first = localAddress & mask, last = first | ~mask;
        if ((previous & mask) != first || last - first < 3) return Array.Empty<IPAddress>();
        uint start = Math.Max(first + 1, previous & 0xffffff00u);
        uint end = Math.Min(last - 1, previous | 0xffu);
        var targets = new List<IPAddress>();
        for (uint value = start; value <= end; value++)
            if (value != previous && value != localAddress)
                targets.Add(new IPAddress(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value }));
        return targets;
    }

    private static IReadOnlyList<(IPAddress Address, string Mac)> ReadTable()
    {
        try
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ReadWindows()
                : ReadLinux(File.ReadLines("/proc/net/arp")).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            return Array.Empty<(IPAddress, string)>();
        }
    }

    internal static IEnumerable<(IPAddress Address, string Mac)> ReadLinux(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 6 && fields[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(fields[2].Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int flags) &&
                (flags & 2) != 0 && FetchLanPresence.ParseReceiverAddress(fields[0]) is { } address &&
                ReadLinuxMac(fields[3]) is { } mac)
                yield return (address, mac);
        }
    }

    private static string? ReadLinuxMac(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 6) return null;
        var bytes = new byte[6];
        for (int i = 0; i < bytes.Length; i++)
            if (parts[i].Length != 2 || !byte.TryParse(parts[i], NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out bytes[i])) return null;
        return MacString(bytes);
    }

    private static IReadOnlyList<(IPAddress Address, string Mac)> ReadWindows()
    {
        uint size = 0;
        const uint insufficientBuffer = 122;
        var results = new List<(IPAddress, string)>();
        if (GetIpNetTable(IntPtr.Zero, ref size, false) != insufficientBuffer || size < 4 || size > 1024 * 1024)
            return results;
        IntPtr table = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetIpNetTable(table, ref size, false) != 0) return results;
            const int rowSize = 24;
            int count = Math.Min(Marshal.ReadInt32(table, 0), ((int)size - 4) / rowSize);
            var bytes = new byte[6];
            var address = new byte[4];
            for (int i = 0; i < count; i++)
            {
                IntPtr row = IntPtr.Add(table, 4 + rowSize * i);
                if (Marshal.ReadInt32(row, 4) != bytes.Length || Marshal.ReadInt32(row, 20) is not (3 or 4)) continue;
                Marshal.Copy(IntPtr.Add(row, 8), bytes, 0, bytes.Length);
                Marshal.Copy(IntPtr.Add(row, 16), address, 0, address.Length);
                if (MacString(bytes) is { } mac) results.Add((new IPAddress(address), mac));
            }
        }
        finally { Marshal.FreeHGlobal(table); }
        return results;
    }

    private static string? MacString(byte[] bytes) =>
        bytes.Length == 6 && (bytes[0] & 1) == 0 && bytes.Any(value => value != 0)
            ? BitConverter.ToString(bytes) : null;

    private static uint Number(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetIpNetTable(IntPtr table, ref uint size, [MarshalAs(UnmanagedType.Bool)] bool order);
}
