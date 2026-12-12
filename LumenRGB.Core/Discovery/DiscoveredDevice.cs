namespace LumenRGB.Core.Discovery;

/// <summary>A LumenRGB device found on the network via mDNS discovery.</summary>
/// <param name="Serial">The device serial number (from the mDNS TXT record), if advertised.</param>
/// <param name="Ip">The device's IPv4 address.</param>
public sealed record DiscoveredDevice(string? Serial, string Ip);
