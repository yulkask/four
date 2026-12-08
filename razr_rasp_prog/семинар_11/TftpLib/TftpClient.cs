using System.Net;
using System.Net.Sockets;

namespace Tftp;

public sealed class TransferResult
{
    public required long Tsize { get; init; }
    public required int BlocksThisSession { get; init; }
    public required bool StoppedEarly { get; init; }
}

public sealed class ClientSettings
{
    public int TimeoutMs { get; init; } = 2000;
    public int Retries { get; init; } = 5;
    public int? StopAfterBlocks { get; init; }
    public CancellationToken Cancellation { get; init; }
    public Action<IReadOnlyDictionary<string, string>>? OnOack { get; init; }
    public Action<long, long>? Progress { get; init; }
}

public static class TftpClient
{
    public static TransferResult Get(
        IPEndPoint server,
        string remoteName,
        Stream output,
        IReadOnlyDictionary<string, string> options,
        ClientSettings settings)
    {
        using var socket = UdpIo.Bind(0);
        var request = Packets.Request(Packets.Rrq, remoteName, "octet", options);
        var first = WaitFirst(socket, server, request, settings);

        IPEndPoint peer = first.From;
        long total = -1;
        var startBlock = BlockFromOptions(options);
        byte[]? pushedData = null;

        var opcode = Packets.Opcode(first.Packet);
        if (opcode == Packets.Oack)
        {
            var accepted = ParseOack(first.Packet);
            if (accepted.TryGetValue("tsize", out var sizeText) && long.TryParse(sizeText, out var size))
                total = size;
            if (accepted.TryGetValue("blkoff", out var offText) && int.TryParse(offText, out var off) && off >= 0)
                startBlock = off + 1;
            settings.OnOack?.Invoke(accepted);
            peer = first.From;
        }
        else if (opcode == Packets.Data)
        {
            pushedData = first.Packet;
        }
        else
        {
            throw new TftpException(4, "Сервер прислал неожиданный ответ на RRQ");
        }

        var logical = startBlock;
        var done = output.CanSeek ? output.Position : (long)(logical - 1) * Packets.BlockSize;
        settings.Progress?.Invoke(done, total);
        var blocks = 0;
        // После OACK подтверждаем его ACK с номером 0. Повторно слать его до прихода DATA
        // нельзя отдельным вызовом: WaitPacket сам отправит этот ACK и будет ждать блок.
        byte[] lastAck = Packets.AckPacket(0);

        while (true)
        {
            settings.Cancellation.ThrowIfCancellationRequested();
            if (settings.StopAfterBlocks is int limit && blocks >= limit)
                return new TransferResult { Tsize = total, BlocksThisSession = blocks, StoppedEarly = true };

            byte[] data;
            if (pushedData is not null)
            {
                data = pushedData;
                pushedData = null;
            }
            else
            {
                data = WaitPacket(socket, peer, lastAck, settings, packet =>
                    Packets.Opcode(packet) == Packets.Data && Packets.Block(packet) == (ushort)logical);
            }

            if (Packets.Opcode(data) != Packets.Data || Packets.Block(data) != (ushort)logical)
                throw new TftpException(0, "Сервер прислал блок не с тем номером");

            var payload = Packets.Payload(data);
            output.Write(payload);
            Flush(output);
            lastAck = Packets.AckPacket((ushort)logical);
            TrySend(socket, peer, lastAck);
            blocks++;
            done += payload.Length;
            settings.Progress?.Invoke(done, total);

            if (payload.Length < Packets.BlockSize)
                return new TransferResult { Tsize = total, BlocksThisSession = blocks, StoppedEarly = false };

            logical++;
        }
    }

    public static TransferResult Put(
        IPEndPoint server,
        string remoteName,
        Stream input,
        IReadOnlyDictionary<string, string> options,
        ClientSettings settings)
    {
        using var socket = UdpIo.Bind(0);
        var request = Packets.Request(Packets.Wrq, remoteName, "octet", options);
        var first = WaitFirst(socket, server, request, settings);
        var peer = first.From;
        var opcode = Packets.Opcode(first.Packet);
        var blkoff = 0;
        long total = input.CanSeek ? input.Length : -1;

        if (opcode == Packets.Oack)
        {
            var accepted = ParseOack(first.Packet);
            if (accepted.TryGetValue("blkoff", out var offText) && int.TryParse(offText, out var off) && off >= 0)
                blkoff = off;
            if (accepted.TryGetValue("tsize", out var sizeText) && long.TryParse(sizeText, out var size))
                total = size;
            settings.OnOack?.Invoke(accepted);
        }
        else if (opcode == Packets.Ack && Packets.Block(first.Packet) == 0)
        {
            blkoff = 0;
        }
        else
        {
            throw new TftpException(4, "Сервер прислал неожиданный ответ на WRQ");
        }

        var offset = (long)blkoff * Packets.BlockSize;
        if (input.CanSeek)
        {
            if (offset > input.Length)
                throw new TftpException(0, "Сервер просит продолжить за концом файла");
            input.Seek(offset, SeekOrigin.Begin);
        }

        var logical = blkoff + 1;
        var done = offset;
        settings.Progress?.Invoke(done, total);
        var blocks = 0;
        var buffer = new byte[Packets.BlockSize];

        while (true)
        {
            settings.Cancellation.ThrowIfCancellationRequested();
            if (settings.StopAfterBlocks is int limit && blocks >= limit)
                return new TransferResult { Tsize = total, BlocksThisSession = blocks, StoppedEarly = true };

            var count = input.Read(buffer, 0, buffer.Length);
            var data = Packets.DataPacket((ushort)logical, buffer.AsSpan(0, count));
            WaitPacket(socket, peer, data, settings, packet =>
                Packets.Opcode(packet) == Packets.Ack && Packets.Block(packet) == (ushort)logical);

            blocks++;
            done += count;
            settings.Progress?.Invoke(done, total);
            if (count < Packets.BlockSize)
                return new TransferResult { Tsize = total, BlocksThisSession = blocks, StoppedEarly = false };

            logical++;
        }
    }

    static int BlockFromOptions(IReadOnlyDictionary<string, string> options)
    {
        if (options.TryGetValue("blkoff", out var text) && int.TryParse(text, out var blkoff) && blkoff >= 0)
            return blkoff + 1;
        return 1;
    }

    static Dictionary<string, string> ParseOack(byte[] packet)
    {
        var fields = Packets.ReadStrings(packet, 2);
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < fields.Count; i += 2)
            options[fields[i]] = fields[i + 1];
        return options;
    }

    static UdpIo.Datagram WaitFirst(Socket socket, IPEndPoint server, byte[] request, ClientSettings settings)
    {
        for (var attempt = 0; attempt <= settings.Retries; attempt++)
        {
            socket.SendTo(request, server);
            var deadline = Environment.TickCount64 + settings.TimeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                var left = (int)Math.Max(1, deadline - Environment.TickCount64);
                var incoming = UdpIo.Receive(socket, left, settings.Cancellation);
                if (incoming is null)
                    break;
                if (!incoming.From.Address.Equals(server.Address))
                {
                    TrySend(socket, incoming.From, Packets.ErrorPacket(5, "Неизвестный TID"));
                    continue;
                }

                var opcode = Packets.Opcode(incoming.Packet);
                if (opcode == Packets.Error)
                    throw new TftpException(0, "Сервер отказал: " + Packets.ErrorMessage(incoming.Packet));
                if (opcode is Packets.Oack or Packets.Data or Packets.Ack)
                    return incoming;
            }
        }

        throw new TftpException(0, "Сервер не ответил");
    }

    static byte[] WaitPacket(
        Socket socket,
        IPEndPoint peer,
        byte[] resend,
        ClientSettings settings,
        Func<byte[], bool> matches)
    {
        for (var attempt = 0; attempt <= settings.Retries; attempt++)
        {
            TrySend(socket, peer, resend);
            var deadline = Environment.TickCount64 + settings.TimeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                var left = (int)Math.Max(1, deadline - Environment.TickCount64);
                var incoming = UdpIo.Receive(socket, left, settings.Cancellation);
                if (incoming is null)
                    break;
                if (!UdpIo.SamePeer(incoming.From, peer))
                {
                    TrySend(socket, incoming.From, Packets.ErrorPacket(5, "Неизвестный TID"));
                    continue;
                }

                if (Packets.Opcode(incoming.Packet) == Packets.Error)
                    throw new TftpException(0, "Сервер отказал: " + Packets.ErrorMessage(incoming.Packet));
                if (matches(incoming.Packet))
                    return incoming.Packet;
            }
        }

        throw new TftpException(0, "Сервер не ответил");
    }

    static void TrySend(Socket socket, IPEndPoint remote, byte[] packet) => socket.SendTo(packet, remote);

    static void Flush(Stream stream)
    {
        if (stream is FileStream file)
            file.Flush(true);
        else
            stream.Flush();
    }
}
