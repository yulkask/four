using System.Net;
using System.Net.Sockets;

namespace Tftp;

static class UdpIo
{
    public static Socket Bind(int port)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(new IPEndPoint(IPAddress.Any, port));
        return socket;
    }

    public sealed record Datagram(byte[] Packet, IPEndPoint From);

    /// <summary>
    /// Ждёт одну датаграмму. null — истёк таймаут. Отмена проверяется чаще, чем раз в весь таймаут,
    /// чтобы Ctrl+C не зависал до конца текущего ожидания.
    /// </summary>
    public static Datagram? Receive(Socket socket, int timeoutMs, CancellationToken cancel)
    {
        var waited = 0;
        var buffer = new byte[4096];
        while (waited < timeoutMs)
        {
            cancel.ThrowIfCancellationRequested();
            var slice = Math.Min(200, timeoutMs - waited);
            if (socket.Poll(slice * 1000, SelectMode.SelectRead))
            {
                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                var size = socket.ReceiveFrom(buffer, ref remote);
                var copy = new byte[size];
                Buffer.BlockCopy(buffer, 0, copy, 0, size);
                return new Datagram(copy, (IPEndPoint)remote);
            }

            waited += slice;
        }

        return null;
    }

    public static bool SamePeer(IPEndPoint left, IPEndPoint right) =>
        left.Port == right.Port && left.Address.Equals(right.Address);
}
