using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Tftp;

/// <summary>
/// UDP-сервер TFTP. На каждый запрос поднимается свой сокет со случайным портом:
/// это TID передачи из RFC 1350. Повторный запрос с того же порта клиента не
/// запускает вторую передачу, пока первая не закончилась (клиент так повторяет RRQ/WRQ,
/// если потерял первый ответ).
/// </summary>
public static class ServerHost
{
    static readonly ConcurrentDictionary<string, byte> InFlight = new();

    public static void Listen(int port, Func<IncomingRequest, Session> accept, int timeoutMs, int retries)
    {
        using var listener = UdpIo.Bind(port);
        Console.WriteLine($"Слушаю UDP-порт {port}. Блок {Packets.BlockSize} байт, таймаут {timeoutMs} мс, повторов {retries}.");
        Console.Out.Flush();

        while (true)
        {
            EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            var buffer = new byte[2048];
            int size;
            try
            {
                size = listener.ReceiveFrom(buffer, ref remote);
            }
            catch (SocketException ex)
            {
                Console.WriteLine($"Ошибка приёма: {ex.Message}");
                continue;
            }

            var packet = new byte[size];
            Buffer.BlockCopy(buffer, 0, packet, 0, size);
            var from = (IPEndPoint)remote;
            var copyTimeout = timeoutMs;
            var copyRetries = retries;
            Task.Run(() => Handle(packet, from, accept, copyTimeout, copyRetries));
        }
    }

    static void Handle(
        byte[] packet,
        IPEndPoint remote,
        Func<IncomingRequest, Session> accept,
        int timeoutMs,
        int retries)
    {
        var key = remote.Address + ":" + remote.Port;
        if (!InFlight.TryAdd(key, 0))
            return;

        try
        {
            IncomingRequest request;
            try
            {
                request = Parse(packet, remote);
            }
            catch (TftpException ex)
            {
                SendError(remote, ex);
                return;
            }

            Session session;
            try
            {
                session = accept(request);
            }
            catch (TftpException ex)
            {
                SendError(remote, ex);
                return;
            }

            using (session)
                Serve(session, remote, timeoutMs, retries);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Сбой передачи с {remote}: {ex.Message}");
        }
        finally
        {
            InFlight.TryRemove(key, out _);
        }
    }

    static IncomingRequest Parse(byte[] packet, IPEndPoint remote)
    {
        var opcode = Packets.Opcode(packet);
        if (opcode is not (Packets.Rrq or Packets.Wrq))
            throw new TftpException(4, "Ожидался RRQ или WRQ");

        var fields = Packets.ReadStrings(packet, 2);
        if (fields.Count < 2 || string.IsNullOrEmpty(fields[0]))
            throw new TftpException(4, "В запросе нет имени файла");

        var mode = fields[1];
        if (!mode.Equals("octet", StringComparison.OrdinalIgnoreCase) &&
            !mode.Equals("netascii", StringComparison.OrdinalIgnoreCase))
            throw new TftpException(4, "Поддерживается режим octet");

        return new IncomingRequest(opcode == Packets.Wrq, fields[0], mode, Packets.ReadOptions(fields), remote);
    }

    static void Serve(Session session, IPEndPoint remote, int timeoutMs, int retries)
    {
        using var socket = UdpIo.Bind(0);
        var finished = false;
        try
        {
            var ok = session.IsWrite
                ? WriteLoop(session, socket, remote, timeoutMs, retries)
                : ReadLoop(session, socket, remote, timeoutMs, retries);
            if (!ok)
            {
                Console.WriteLine($"Нет ответа от {remote}, передача остановлена. Уже принятые данные сохранены.");
                return;
            }

            session.Complete();
            finished = true;
        }
        catch (TftpException ex)
        {
            TrySend(socket, remote, Packets.ErrorPacket(ex.Code, ex.Message));
            Console.WriteLine($"Ошибка для {remote}: {ex.Message}");
        }
        catch (PeerStoppedException ex)
        {
            Console.WriteLine($"{remote}: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            TrySend(socket, remote, Packets.ErrorPacket(3, "Не удалось записать данные"));
            Console.WriteLine($"Ошибка записи для {remote}: {ex.Message}");
        }
        finally
        {
            if (session.Progress is not null)
                Console.WriteLine();
            // Complete уже перенёс готовый файл. Fail только закрывает поток и оставляет .part.
            if (!finished)
                session.Fail();
        }
    }

    static bool ReadLoop(Session session, Socket socket, IPEndPoint remote, int timeoutMs, int retries)
    {
        if (session.Options.Count > 0)
        {
            var oack = Packets.OackPacket(session.Options);
            if (!WaitAck(socket, remote, oack, 0, timeoutMs, retries))
                return false;
        }

        var logical = session.FirstBlock;
        var done = (long)(logical - 1) * Packets.BlockSize;
        session.Progress?.Invoke(done, session.Total);
        var buffer = new byte[Packets.BlockSize];

        while (true)
        {
            var count = session.Read(logical, buffer);
            if (count is < 0 or > Packets.BlockSize)
                throw new TftpException(0, "Некорректный размер блока");

            var data = Packets.DataPacket((ushort)logical, buffer.AsSpan(0, count));
            if (!WaitAck(socket, remote, data, (ushort)logical, timeoutMs, retries))
                return false;

            done += count;
            session.Progress?.Invoke(done, session.Total);
            if (count < Packets.BlockSize)
                return true;

            logical++;
        }
    }

    static bool WriteLoop(Session session, Socket socket, IPEndPoint remote, int timeoutMs, int retries)
    {
        // На запись с опциями первым ответом идёт OACK, без опций — ACK 0.
        // Дальше клиент сразу шлёт DATA, отдельный ACK 0 на OACK при записи не нужен (RFC 2347).
        var hello = session.Options.Count > 0
            ? Packets.OackPacket(session.Options)
            : Packets.AckPacket(0);
        TrySend(socket, remote, hello);

        var logical = session.FirstBlock;
        var done = (long)(logical - 1) * Packets.BlockSize;
        session.Progress?.Invoke(done, session.Total);
        byte[] lastReply = hello;
        var gotBlock = false;
        ushort lastBlock = 0;
        var misses = 0;

        while (misses <= retries)
        {
            var incoming = UdpIo.Receive(socket, timeoutMs, CancellationToken.None);
            if (incoming is null)
            {
                misses++;
                TrySend(socket, remote, lastReply);
                continue;
            }

            if (!UdpIo.SamePeer(incoming.From, remote))
            {
                TrySend(socket, incoming.From, Packets.ErrorPacket(5, "Неизвестный TID"));
                continue;
            }

            var opcode = Packets.Opcode(incoming.Packet);
            if (opcode == Packets.Error)
                throw new PeerStoppedException("клиент прислал ошибку: " + Packets.ErrorMessage(incoming.Packet));

            if (opcode != Packets.Data || incoming.Packet.Length < 4)
                continue;

            var block = Packets.Block(incoming.Packet);
            if (block == (ushort)logical)
            {
                var payload = Packets.Payload(incoming.Packet);
                session.Write(logical, payload);
                lastReply = Packets.AckPacket(block);
                TrySend(socket, remote, lastReply);
                lastBlock = block;
                gotBlock = true;
                misses = 0;
                done += payload.Length;
                session.Progress?.Invoke(done, session.Total);
                if (payload.Length < Packets.BlockSize)
                    return true;

                logical++;
                continue;
            }

            if (gotBlock && block == lastBlock)
            {
                TrySend(socket, remote, lastReply);
                continue;
            }
        }

        return false;
    }

    static bool WaitAck(Socket socket, IPEndPoint remote, byte[] packet, ushort block, int timeoutMs, int retries)
    {
        for (var attempt = 0; attempt <= retries; attempt++)
        {
            TrySend(socket, remote, packet);
            var deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                var left = (int)Math.Max(1, deadline - Environment.TickCount64);
                var incoming = UdpIo.Receive(socket, left, CancellationToken.None);
                if (incoming is null)
                    break;

                if (!UdpIo.SamePeer(incoming.From, remote))
                {
                    TrySend(socket, incoming.From, Packets.ErrorPacket(5, "Неизвестный TID"));
                    continue;
                }

                var opcode = Packets.Opcode(incoming.Packet);
                if (opcode == Packets.Error)
                    throw new PeerStoppedException("клиент прислал ошибку: " + Packets.ErrorMessage(incoming.Packet));

                if (opcode == Packets.Ack && incoming.Packet.Length >= 4 && Packets.Block(incoming.Packet) == block)
                    return true;
            }
        }

        return false;
    }

    static void SendError(IPEndPoint remote, TftpException ex)
    {
        try
        {
            using var socket = UdpIo.Bind(0);
            socket.SendTo(Packets.ErrorPacket(ex.Code, ex.Message), remote);
        }
        catch (SocketException error)
        {
            Console.WriteLine($"Не удалось отправить ERROR: {error.Message}");
        }

        Console.WriteLine($"Отказ {remote}: {ex.Message}");
    }

    static void TrySend(Socket socket, IPEndPoint remote, byte[] packet)
    {
        socket.SendTo(packet, remote);
    }
}
