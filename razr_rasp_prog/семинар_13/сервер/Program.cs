// Задание 3. HTTP-Камень, Ножницы, Бумага.
//
// Обмен идёт через System.Net.Sockets.Socket: Bind, Listen, Accept, Receive, Send.
// Сервер слушает порт 8888 и принимает POST /play.
// Ход клиента приходит в заголовке X-Player-Move: rock, scissors или paper.
// Свой ход сервер выбирает сам. Победитель считается по правилам:
// камень бьёт ножницы, ножницы бьют бумагу, бумага бьёт камень.
// Результат партии лежит в заголовках ответа, а не в теле:
//   X-Server-Move — ход сервера
//   X-Result — итог для клиента: win, lose или draw
// Тело ответа — короткая строка «Round completed. Check headers».
// Нет заголовка или в нём неверный ход — 400 Bad Request.

using System.Net;
using System.Net.Sockets;
using System.Text;

const int Port = 8888;
const int MaxHeaderBytes = 8192; // защита от клиента, который шлёт заголовки без конца
const string BodyOk = "Round completed. Check headers"; // по заданию результат не в теле, а в заголовках

var moves = new[] { "rock", "scissors", "paper" };

// Потоковый сокет IPv4. HTTP едет поверх него, но слушаем и разбираем протокол сами.
var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
try
{
    // Только localhost: клиент по заданию ходит на 127.0.0.1:8888.
    listener.Bind(new IPEndPoint(IPAddress.Loopback, Port));
    listener.Listen(16);
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Не удалось занять порт {Port}: {ex.Message}");
    listener.Dispose();
    return 1;
}

// Ctrl+C закрывает слушающий сокет. Accept тогда выходит из ожидания.
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    listener.Close();
};

Console.WriteLine($"HTTP-камень-ножницы-бумага слушает localhost:{Port}, путь POST /play. Остановка: Ctrl+C.");

while (true)
{
    Socket client;
    try
    {
        client = listener.Accept();
    }
    catch (SocketException)
    {
        break;
    }
    catch (ObjectDisposedException)
    {
        break;
    }

    var remote = client.RemoteEndPoint;
    // Отдельный поток на соединение, чтобы следующий Accept не ждал конца текущей партии.
    new Thread(() => Serve(client, remote, moves)) { IsBackground = true }.Start();
}

listener.Dispose();
Console.WriteLine("Сервер остановлен.");
return 0;

static void Serve(Socket client, EndPoint? remote, string[] moves)
{
    try
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;

            // Ход лежит в заголовке, тело запроса не нужно: читаем до пустой строки.
            if (!TryReadHeaders(client, out var head))
                return;

            // Первая строка — «POST /play HTTP/1.1», дальше заголовки.
            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !TryParseRequest(lines[0], out var method, out var path))
            {
                WriteResponse(client, 400, "Bad Request", null, "Не удалось разобрать строку запроса.");
                return;
            }

            var headers = ParseHeaders(lines.Skip(1));
            Console.WriteLine($"{remote} {method} {path}");

            if (!string.Equals(method, "POST", StringComparison.Ordinal))
            {
                WriteResponse(client, 405, "Method Not Allowed", null, "Нужен метод POST.");
                return;
            }

            if (!string.Equals(path, "/play", StringComparison.Ordinal))
            {
                WriteResponse(client, 404, "Not Found", null, "Партия играется по пути /play.");
                return;
            }

            // По заданию нет заголовка или в нём не rock/scissors/paper — 400 с понятным текстом.
            if (!headers.TryGetValue("X-Player-Move", out var playerMove) || playerMove.Length == 0)
            {
                WriteResponse(client, 400, "Bad Request", null, "Заголовок X-Player-Move отсутствует.");
                return;
            }

            playerMove = playerMove.Trim().ToLowerInvariant();
            if (Array.IndexOf(moves, playerMove) < 0)
            {
                WriteResponse(
                    client,
                    400,
                    "Bad Request",
                    null,
                    "Заголовок X-Player-Move должен содержать rock, scissors или paper.");
                return;
            }

            // Свой ход сервер выбирает сам, клиент его заранее не знает.
            var serverMove = moves[Random.Shared.Next(moves.Length)];
            var result = ResultForClient(playerMove, serverMove);

            // X-Server-Move и X-Result — единственное место, где лежит исход партии.
            WriteResponse(
                client,
                200,
                "OK",
                [("X-Server-Move", serverMove), ("X-Result", result)],
                BodyOk);

            Console.WriteLine($"  клиент={playerMove} сервер={serverMove} итог={result}");
        }
    }
    catch (SocketException ex)
    {
        Console.Error.WriteLine($"{remote}: {ex.Message}");
    }
    catch (IOException ex)
    {
        Console.Error.WriteLine($"{remote}: {ex.Message}");
    }
}

// Итог считается со стороны клиента: win, если его ход бьёт ход сервера.
static string ResultForClient(string player, string server)
{
    if (player == server)
        return "draw";

    var playerWins = (player, server) is ("rock", "scissors")
        or ("scissors", "paper")
        or ("paper", "rock");
    return playerWins ? "win" : "lose";
}

// Строка запроса: «POST /play HTTP/1.1». Знак '?' и то, что после него, к пути не относится.
static bool TryParseRequest(string requestLine, out string method, out string path)
{
    method = "";
    path = "";
    var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length < 2)
        return false;

    method = parts[0];
    var rawPath = parts[1];
    var query = rawPath.IndexOf('?');
    path = query >= 0 ? rawPath[..query] : rawPath;
    return true;
}

// Каждая строка заголовка — «Имя: значение». Имена сравниваются без учёта регистра.
static Dictionary<string, string> ParseHeaders(IEnumerable<string> lines)
{
    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var line in lines)
    {
        if (line.Length == 0)
            break;

        var colon = line.IndexOf(':');
        if (colon <= 0)
            continue;

        var name = line[..colon].Trim();
        var value = line[(colon + 1)..].Trim();
        headers[name] = value;
    }

    return headers;
}

// Receive может вернуть только часть запроса. Копим байты, пока не встретится \r\n\r\n.
static bool TryReadHeaders(Socket socket, out string head)
{
    head = "";
    var data = new MemoryStream();
    var buffer = new byte[1024];

    while (true)
    {
        int read;
        try
        {
            read = socket.Receive(buffer, SocketFlags.None);
        }
        catch (SocketException)
        {
            return false;
        }

        if (read == 0)
            return false;

        data.Write(buffer, 0, read);
        if (HeaderEnd(data.GetBuffer(), (int)data.Length) >= 0)
            break;

        if (data.Length > MaxHeaderBytes)
            return false;
    }

    var end = HeaderEnd(data.GetBuffer(), (int)data.Length);
    head = Encoding.ASCII.GetString(data.GetBuffer(), 0, end);
    return true;
}

// Индекс пустой строки, которой заканчиваются заголовки. -1, если её ещё нет в буфере.
static int HeaderEnd(byte[] data, int length)
{
    for (var i = 0; i + 3 < length; i++)
    {
        if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            return i;
    }

    return -1;
}

// Ответ: статус, заголовки, пустая строка, тело. Длина считается по байтам UTF-8.
static void WriteResponse(Socket socket, int status, string reason, (string Name, string Value)[]? headers, string body)
{
    var bodyBytes = Encoding.UTF8.GetBytes(body);
    var text = new StringBuilder();
    text.Append($"HTTP/1.1 {status} {reason}\r\n");
    if (headers is not null)
    {
        foreach (var (name, value) in headers)
            text.Append($"{name}: {value}\r\n");
    }

    text.Append("Content-Type: text/plain; charset=utf-8\r\n");
    text.Append($"Content-Length: {bodyBytes.Length}\r\n");
    text.Append("Connection: close\r\n");
    text.Append("\r\n");

    SendAll(socket, Encoding.ASCII.GetBytes(text.ToString()));
    SendAll(socket, bodyBytes);
}

// Один вызов Send не обязан отправить весь буфер, поэтому шлём в цикле.
static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}
