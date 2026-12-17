using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MyForest.Core;

namespace MyForest.App;

public static class Network
{
    static readonly string[] VirtualHints = ["vEthernet", "Virtual", "VMware", "VirtualBox", "WSL", "Hyper-V", "Loopback", "Bluetooth", "Tailscale", "ZeroTier"];

    static IEnumerable<NetworkInterface> UpInterfaces() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n =>
            n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback);

    static bool NameHas(NetworkInterface nic, string hint) =>
        nic.Name.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
        nic.Description.Contains(hint, StringComparison.OrdinalIgnoreCase);

    /// IPv4 privadas de las interfaces reales del PC (Wi-Fi o Ethernet), primero las que tienen
    /// puerta de enlace: son las que el celular puede alcanzar en la red de la casa.
    public static List<string> LanAddresses()
    {
        var found = new List<(string ip, bool gateway)>();
        foreach (var nic in UpInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel || VirtualHints.Any(h => NameHas(nic, h))) continue;
            var props = nic.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                             !g.Address.Equals(IPAddress.Any));
            foreach (var addr in props.UnicastAddresses)
                if (NetAddress.IsPrivate(addr.Address)) found.Add((addr.Address.ToString(), hasGateway));
        }
        return found.OrderByDescending(f => f.gateway).Select(f => f.ip).Distinct().ToList();
    }

    /// IP del PC dentro de la red de Tailscale (100.x.y.z), o `null` si Tailscale no está
    /// instalado o conectado. Con ella el celular llega al PC desde cualquier red.
    public static string? TailscaleAddress() =>
        UpInterfaces()
            .OrderByDescending(n => NameHas(n, "Tailscale"))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(NetAddress.IsTailscale)
            ?.ToString();
}
