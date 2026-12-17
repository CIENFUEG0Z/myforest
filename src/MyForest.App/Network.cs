using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MyForest.App;

public static class Network
{
    static readonly string[] VirtualHints = ["vEthernet", "Virtual", "VMware", "VirtualBox", "WSL", "Hyper-V", "Loopback", "Bluetooth", "Tailscale", "ZeroTier"];

    /// IPv4 privadas de las interfaces reales del PC (Wi-Fi o Ethernet), primero las que tienen
    /// puerta de enlace: son las que el celular puede alcanzar en la red de la casa.
    public static List<string> LanAddresses()
    {
        var found = new List<(string ip, bool gateway)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            if (VirtualHints.Any(h => nic.Name.Contains(h, StringComparison.OrdinalIgnoreCase) ||
                                      nic.Description.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;
            var props = nic.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                             !g.Address.Equals(IPAddress.Any));
            foreach (var addr in props.UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IsPrivate(addr.Address)) found.Add((addr.Address.ToString(), hasGateway));
            }
        }
        return found.OrderByDescending(f => f.gateway).Select(f => f.ip).Distinct().ToList();
    }

    static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }
}
