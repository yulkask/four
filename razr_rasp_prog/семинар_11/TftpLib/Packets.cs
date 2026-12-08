using System.Text;

namespace Tftp;

/// <summary>
/// Сборка и разбор датаграмм TFTP (RFC 1350) и опций (RFC 2347, RFC 2349).
/// Все многобайтовые поля — big-endian, строки заканчиваются нулевым байтом.
/// </summary>
public static class Packets
{
    public const int BlockSize = 512;

    public const ushort Rrq = 1;
    public const ushort Wrq = 2;
    public const ushort Data = 3;
    public const ushort Ack = 4;
    public const ushort Error = 5;
    public const ushort Oack = 6;

    public static byte[] Request(ushort opcode, string name, string mode, IReadOnlyDictionary<string, string>? options)
    {
        using var stream = new MemoryStream();
        WriteU16(stream, opcode);
        WriteZ(stream, name);
        WriteZ(stream, mode);
        if (options is not null)
        {
            foreach (var pair in options)
            {
                WriteZ(stream, pair.Key);
                WriteZ(stream, pair.Value);
            }
        }

        return stream.ToArray();
    }

    public static byte[] OackPacket(IReadOnlyDictionary<string, string> options)
    {
        using var stream = new MemoryStream();
        WriteU16(stream, Oack);
        foreach (var pair in options)
        {
            WriteZ(stream, pair.Key);
            WriteZ(stream, pair.Value);
        }

        return stream.ToArray();
    }

    public static byte[] DataPacket(ushort block, ReadOnlySpan<byte> payload)
    {
        var packet = new byte[4 + payload.Length];
        packet[1] = (byte)Data;
        packet[2] = (byte)(block >> 8);
        packet[3] = (byte)block;
        payload.CopyTo(packet.AsSpan(4));
        return packet;
    }

    public static byte[] AckPacket(ushort block)
    {
        return
        [
            0,
            (byte)Ack,
            (byte)(block >> 8),
            (byte)block
        ];
    }

    public static byte[] ErrorPacket(ushort code, string message)
    {
        var text = Encoding.UTF8.GetBytes(message);
        var packet = new byte[5 + text.Length];
        packet[1] = (byte)Error;
        packet[2] = (byte)(code >> 8);
        packet[3] = (byte)code;
        text.CopyTo(packet.AsSpan(4));
        return packet;
    }

    public static ushort Opcode(byte[] packet)
    {
        if (packet.Length < 2)
            throw new TftpException(4, "Слишком короткий пакет");
        return (ushort)((packet[0] << 8) | packet[1]);
    }

    public static ushort Block(byte[] packet)
    {
        if (packet.Length < 4)
            throw new TftpException(4, "В пакете нет номера блока");
        return (ushort)((packet[2] << 8) | packet[3]);
    }

    public static ReadOnlySpan<byte> Payload(byte[] packet) => packet.AsSpan(4);

    /// <summary>
    /// Читает подряд идущие строки, разделённые нулевым байтом.
    /// Хвост без завершающего нуля игнорируется: по стандарту каждая строка заканчивается нулём.
    /// </summary>
    public static List<string> ReadStrings(byte[] packet, int offset)
    {
        var fields = new List<string>();
        var start = offset;
        for (var i = offset; i < packet.Length; i++)
        {
            if (packet[i] != 0)
                continue;
            fields.Add(Encoding.UTF8.GetString(packet, start, i - start));
            start = i + 1;
        }

        return fields;
    }

    public static Dictionary<string, string> ReadOptions(IReadOnlyList<string> fields)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 2; i + 1 < fields.Count; i += 2)
            options[fields[i]] = fields[i + 1];
        return options;
    }

    public static string ErrorMessage(byte[] packet)
    {
        if (packet.Length < 4)
            return "пустой пакет ошибки";
        var code = (packet[2] << 8) | packet[3];
        var text = ReadStrings(packet, 4);
        var message = text.Count > 0 && text[0].Length > 0 ? text[0] : "без текста";
        return $"{message} (код {code})";
    }

    static void WriteU16(Stream stream, ushort value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    static void WriteZ(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes);
        stream.WriteByte(0);
    }
}
