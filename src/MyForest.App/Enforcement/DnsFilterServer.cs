using System.Net;
using System.Net.Sockets;
using MyForest.Core;
using MyForest.Core.Blocking;

namespace MyForest.App.Enforcement;

/// Servidor DNS para el celular: con el DNS de la Wi-Fi del teléfono apuntando a la IP del PC,
/// responde `0.0.0.0` a los dominios bloqueados durante la sesión y reenvía todo lo demás a los
/// DNS reales (`BlockConfig.DnsUpstream`). Fuera de sesión no bloquea nada: sólo reenvía.
///
/// Si el PC está apagado, el celular usa su DNS 2 (el router) y navega normal.
public sealed class DnsFilterServer(int port, Func<BlockSet> currentSet, Func<IReadOnlyList<string>> upstreams, EnforcementStatus status)
{
    UdpClient? _socket;

    public void Start(CancellationToken ct)
    {
        try
        {
            _socket = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            // Sin esto, un ICMP "puerto inalcanzable" de un cliente corta ReceiveAsync en Windows.
            const int SIO_UDP_CONNRESET = -1744830452;
            _socket.Client.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
        }
        catch (SocketException ex)
        {
            status.DnsOk = false;
            status.DnsError = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"El puerto {port} está ocupado (¿Zona con cobertura inalámbrica móvil o Hyper-V activos?). El celular no se bloquea."
                : $"No se pudo abrir el DNS en el puerto {port}: {ex.Message}. ¿La app corre como administrador?";
            Log.Write(status.DnsError);
            return;
        }
        _ = Task.Run(() => Loop(ct), ct);
    }

    async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try
            {
                received = await _socket!.ReceiveAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => Handle(received), ct);
        }
    }

    async Task Handle(UdpReceiveResult received)
    {
        var query = received.Buffer;
        Interlocked.Increment(ref status.DnsQueries);
        try
        {
            var q = DnsMessage.ParseQuery(query);
            byte[]? answer;
            if (q is not null && currentSet().IsBlockedHost(q.Name))
            {
                Interlocked.Increment(ref status.DnsBlocked);
                answer = DnsMessage.BlockedResponse(query, q);
            }
            else
            {
                answer = await Forward(query);
            }
            if (answer is not null) await _socket!.SendAsync(answer, received.RemoteEndPoint);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Cliente que se fue o socket cerrándose: la consulta se pierde y el cliente reintenta.
        }
    }

    async Task<byte[]?> Forward(byte[] query)
    {
        foreach (var server in upstreams())
        {
            if (!IPAddress.TryParse(server, out var ip)) continue;
            using var client = new UdpClient(ip.AddressFamily);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await client.SendAsync(query, new IPEndPoint(ip, 53), timeout.Token);
                var reply = await client.ReceiveAsync(timeout.Token);
                return reply.Buffer;
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException) { }
        }
        return null;
    }

    public void Stop() => _socket?.Dispose();
}
