using System.Net;
using System.Net.Sockets;

namespace MyForest.Core;

/// Clasificación de direcciones IPv4 para saber por dónde puede llegar el celular.
public static class NetAddress
{
    /// Red local de la casa (RFC 1918).
    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    /// Rango que Tailscale asigna a cada dispositivo de la red privada (100.64.0.0/10).
    public static bool IsTailscale(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 100 && (b[1] & 0xC0) == 64;
    }
}
