using System.Text;

namespace MyForest.Core.Blocking;

/// Lo mínimo de un mensaje DNS (RFC 1035) para filtrar: leer la pregunta de una consulta y
/// armar la respuesta de "bloqueado". Lo que no se bloquea se reenvía tal cual, sin decodificar.
public static class DnsMessage
{
    public const ushort TypeA = 1, TypeAAAA = 28;
    /// TTL corto: al terminar la sesión el celular vuelve a resolver en segundos.
    public const uint BlockedTtl = 10;

    public sealed record Question(ushort Id, string Name, ushort Type, ushort Class, int End);

    /// Devuelve la primera pregunta de una consulta estándar, o `null` si el paquete no es una
    /// consulta que entendamos (en ese caso se reenvía sin filtrar).
    public static Question? ParseQuery(ReadOnlySpan<byte> msg)
    {
        if (msg.Length < 12) return null;
        var flags = (ushort)((msg[2] << 8) | msg[3]);
        var isResponse = (flags & 0x8000) != 0;
        var opcode = (flags >> 11) & 0xF;
        var qdcount = (msg[4] << 8) | msg[5];
        if (isResponse || opcode != 0 || qdcount < 1) return null;

        var labels = new List<string>();
        var i = 12;
        while (true)
        {
            if (i >= msg.Length) return null;
            int len = msg[i++];
            if (len == 0) break;
            if ((len & 0xC0) != 0 || i + len > msg.Length) return null; // sin compresión en la pregunta
            labels.Add(Encoding.ASCII.GetString(msg.Slice(i, len)));
            i += len;
            if (labels.Count > 127) return null;
        }
        if (i + 4 > msg.Length) return null;
        var type = (ushort)((msg[i] << 8) | msg[i + 1]);
        var cls = (ushort)((msg[i + 2] << 8) | msg[i + 3]);
        return new Question((ushort)((msg[0] << 8) | msg[1]), string.Join('.', labels).ToLowerInvariant(), type, cls, i + 4);
    }

    /// Respuesta a una consulta bloqueada: `0.0.0.0` para A, `::` para AAAA y respuesta vacía
    /// (NOERROR) para el resto, así la app falla al instante en vez de esperar un timeout.
    public static byte[] BlockedResponse(ReadOnlySpan<byte> query, Question q)
    {
        var rdata = q.Type switch
        {
            TypeA => new byte[4],
            TypeAAAA => new byte[16],
            _ => null,
        };
        var outMsg = new List<byte>(q.End + 32);
        outMsg.AddRange(query[..q.End].ToArray());
        // Cabecera: QR=1, conserva opcode y RD, RA=1, RCODE=0; una pregunta, sin autoridad ni extra.
        var rd = query[2] & 0x01;
        outMsg[2] = (byte)(0x80 | rd);
        outMsg[3] = 0x80;
        outMsg[4] = 0; outMsg[5] = 1;
        outMsg[6] = 0; outMsg[7] = (byte)(rdata is null ? 0 : 1);
        outMsg[8] = 0; outMsg[9] = 0; outMsg[10] = 0; outMsg[11] = 0;
        if (rdata is not null)
        {
            outMsg.AddRange([0xC0, 0x0C]); // nombre: puntero a la pregunta
            outMsg.AddRange([(byte)(q.Type >> 8), (byte)q.Type, (byte)(q.Class >> 8), (byte)q.Class]);
            outMsg.AddRange([(byte)(BlockedTtl >> 24), (byte)(BlockedTtl >> 16), (byte)(BlockedTtl >> 8), (byte)BlockedTtl]);
            outMsg.AddRange([(byte)(rdata.Length >> 8), (byte)rdata.Length]);
            outMsg.AddRange(rdata);
        }
        return outMsg.ToArray();
    }

    /// Arma una consulta (para tests y para diagnosticar).
    public static byte[] BuildQuery(ushort id, string name, ushort type)
    {
        var b = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            b.Add((byte)label.Length);
            b.AddRange(Encoding.ASCII.GetBytes(label));
        }
        b.Add(0);
        b.AddRange([(byte)(type >> 8), (byte)type, 0, 1]);
        return b.ToArray();
    }
}
