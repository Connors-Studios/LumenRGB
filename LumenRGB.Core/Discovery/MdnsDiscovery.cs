using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LumenRGB.Core.Discovery;

/// <summary>
/// mDNS-based discovery of LumenRGB devices. Sends a PTR query for the
/// <c>_lumenrgb._tcp</c> service, collects multicast and unicast replies, and
/// returns the devices that advertise a LumenRGB service along with their IP and
/// serial number. Mirrors the behaviour of the reference <c>discoverer.py</c>.
/// </summary>
public static class MdnsDiscovery
{
    private const string MdnsAddress = "224.0.0.251";
    private const int MdnsPort = 5353;
    private const string LumenRgbService = "_lumenrgb._tcp.local.";

    /// <summary>Discover LumenRGB devices on the local network (3 second scan).</summary>
    public static List<DiscoveredDevice> DiscoverLumenRgb() => DiscoverLumenRgb(TimeSpan.FromSeconds(3));

    /// <summary>Discover LumenRGB devices on the local network within the given timeout.</summary>
    public static List<DiscoveredDevice> DiscoverLumenRgb(TimeSpan timeout)
    {
        var iface = LocalInterfaceIp();
        var sockets = OpenSockets(iface);
        try
        {
            var query = BuildMdnsQuery(LumenRgbService);
            var target = new IPEndPoint(IPAddress.Parse(MdnsAddress), MdnsPort);

            // Send the query twice (mDNS responders commonly expect repeated queries).
            foreach (var s in sockets) s.SendTo(query, target);
            Thread.Sleep(100);
            foreach (var s in sockets) s.SendTo(query, target);

            var packets = new List<(byte[] Data, string SrcIp)>();
            var buffer = new byte[4096];
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                foreach (var s in sockets)
                {
                    if (s.Available <= 0) continue;
                    EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    int n = s.ReceiveFrom(buffer, ref ep);
                    if (n > 0)
                    {
                        var src = (ep as IPEndPoint)?.Address.ToString() ?? "0.0.0.0";
                        packets.Add((buffer.AsSpan(0, n).ToArray(), src));
                    }
                }
                Thread.Sleep(5);
            }

            return Aggregate(packets);
        }
        finally
        {
            foreach (var s in sockets) s.Dispose();
        }
    }

    // ------------------------------------------------------------------
    // Aggregation
    // ------------------------------------------------------------------

    private static List<DiscoveredDevice> Aggregate(List<(byte[] Data, string SrcIp)> packets)
    {
        var devices = new Dictionary<string, DeviceInfo>();
        foreach (var (data, srcIp) in packets)
        {
            if (!devices.TryGetValue(srcIp, out var info))
            {
                info = new DeviceInfo(srcIp);
                devices[srcIp] = info;
            }

            foreach (var (name, rtype, rdata) in ParseMdnsResponse(data))
            {
                if (name.Contains("lumenrgb", StringComparison.OrdinalIgnoreCase))
                    info.Matched = true;

                if (rtype == 12) // PTR — rdata names an instance
                {
                    var (instance, _) = ParseName(rdata, 0);
                    if (instance.Contains("lumenrgb", StringComparison.OrdinalIgnoreCase))
                        info.Matched = true;
                }
                else if (rtype == 16) // TXT — key=value pairs
                {
                    int pos = 0;
                    while (pos < rdata.Length)
                    {
                        int slen = rdata[pos];
                        pos++;
                        if (pos + slen > rdata.Length) break;
                        var entry = Encoding.UTF8.GetString(rdata, pos, slen);
                        pos += slen;
                        int eq = entry.IndexOf('=');
                        if (eq > 0 && entry[..eq].Equals("serial", StringComparison.OrdinalIgnoreCase))
                        {
                            info.Serial = entry[(eq + 1)..];
                            info.Matched = true;
                        }
                    }
                }
                else if (rtype == 1 && rdata.Length == 4) // A record — resolved IP
                {
                    info.Ip = new IPAddress(rdata).ToString();
                }
            }
        }

        return devices.Values
            .Where(d => d.Matched)
            .Select(d => new DiscoveredDevice(d.Serial, d.Ip))
            .ToList();
    }

    private sealed class DeviceInfo
    {
        public string Ip { get; set; }
        public string? Serial { get; set; }
        public bool Matched { get; set; }
        public DeviceInfo(string ip) => Ip = ip;
    }

    // ------------------------------------------------------------------
    // Socket setup
    // ------------------------------------------------------------------

    private static string LocalInterfaceIp()
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect("8.8.8.8", 80); // UDP connect only selects the outbound interface
            return (probe.LocalEndPoint as IPEndPoint)?.Address.ToString() ?? "0.0.0.0";
        }
        catch
        {
            return "0.0.0.0";
        }
    }

    private static List<Socket> OpenSockets(string iface)
    {
        var sockets = new List<Socket>();
        var ifaceAddr = IPAddress.Parse(iface);

        // Multicast socket on 5353 — catches multicast replies (best effort; the OS
        // mDNS responder may already hold the port, in which case we rely on unicast).
        try
        {
            var m = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            m.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            m.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
            m.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            // Join the mDNS group on the chosen interface (ip_mreq = group + interface).
            var mreq = new byte[8];
            Buffer.BlockCopy(IPAddress.Parse(MdnsAddress).GetAddressBytes(), 0, mreq, 0, 4);
            Buffer.BlockCopy(ifaceAddr.GetAddressBytes(), 0, mreq, 4, 4);
            m.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, mreq);
            m.ReceiveTimeout = 100;
            sockets.Add(m);
        }
        catch
        {
            // Non-fatal — the unicast socket below still catches QU replies.
        }

        // Ephemeral socket bound to the interface — catches unicast (QU) replies.
        var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        u.Bind(new IPEndPoint(ifaceAddr, 0));
        u.ReceiveTimeout = 100;
        sockets.Add(u);

        return sockets;
    }

    // ------------------------------------------------------------------
    // mDNS packet building + parsing
    // ------------------------------------------------------------------

    private static byte[] BuildMdnsQuery(string service)
    {
        using var ms = new MemoryStream();
        // Header: ID=0, flags=0, qdcount=1, ancount=0, nscount=0, arcount=0
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 1);
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 0);
        // Question name (labels)
        foreach (var label in service.Split('.'))
        {
            if (label.Length == 0) continue;
            ms.WriteByte((byte)label.Length);
            ms.Write(Encoding.ASCII.GetBytes(label));
        }
        ms.WriteByte(0);
        WriteUInt16(ms, 12);     // type: PTR
        WriteUInt16(ms, 0x8001); // class: IN + QU (request unicast reply)
        return ms.ToArray();
    }

    private static (string Name, int Offset) ParseName(byte[] data, int offset)
    {
        var labels = new List<string>();
        var visited = new HashSet<int>();
        while (offset < data.Length)
        {
            int length = data[offset];
            if (length == 0)
            {
                offset++;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (offset + 1 >= data.Length) break;
                int ptr = ((length & 0x3F) << 8) | data[offset + 1];
                if (visited.Contains(ptr)) break;
                visited.Add(ptr);
                var (rest, _) = ParseName(data, ptr);
                labels.Add(rest);
                offset += 2;
                break;
            }
            else
            {
                offset++;
                if (offset + length > data.Length) break;
                labels.Add(Encoding.ASCII.GetString(data, offset, length));
                offset += length;
            }
        }
        return (string.Join(".", labels), offset);
    }

    private static List<(string Name, int Rtype, byte[] Rdata)> ParseMdnsResponse(byte[] data)
    {
        var records = new List<(string, int, byte[])>();
        if (data.Length < 12) return records;

        int qdcount = ReadUInt16(data, 4);
        int ancount = ReadUInt16(data, 6);
        int arcount = ReadUInt16(data, 10);
        int offset = 12;

        // Skip the question section (name + type + class).
        for (int i = 0; i < qdcount; i++)
        {
            var (_, off) = ParseName(data, offset);
            offset = off + 4;
        }

        for (int i = 0; i < ancount + arcount; i++)
        {
            if (offset >= data.Length) break;
            var (name, off) = ParseName(data, offset);
            offset = off;
            if (offset + 10 > data.Length) break;
            int rtype = ReadUInt16(data, offset);
            int rdlen = ReadUInt16(data, offset + 8);
            offset += 10;
            if (offset + rdlen > data.Length) break;
            var rdata = new byte[rdlen];
            Array.Copy(data, offset, rdata, 0, rdlen);
            offset += rdlen;
            records.Add((name, rtype, rdata));
        }

        return records;
    }

    // ------------------------------------------------------------------
    // Byte helpers
    // ------------------------------------------------------------------

    private static int ReadUInt16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

    private static void WriteUInt16(Stream ms, int value)
    {
        ms.WriteByte((byte)(value >> 8));
        ms.WriteByte((byte)(value & 0xFF));
    }
}
