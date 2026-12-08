// Задание 1. Клиент HTTP-счётчика сессий.
//
// Подключение через Socket.Connect, запрос уходит Socket.Send, ответ читается Socket.Receive.
// TcpClient не используется. Первый GET уходит без Cookie. Из ответа забирается Set-Cookie,
// и каждый следующий запрос сам подставляет заголовок Cookie.
// Число визитов — первый аргумент, по умолчанию 3.

using System.Net;
using System.Net.Sockets;
using System.Text;

const string Host = "127.0.0.1";
const int Port = 9999;

// Сколько раз сходить на /visit. Без аргумента — три запроса, чтобы было видно рост счётчика.
var visits = 3;
if (args.Length > 0 && (!int.TryParse(args[0], out visits) || visits < 1))
{
    Console.Error.WriteLine("Использование: dotnet run --project клиент -- [число_запросов]");
    return 1;
}

// null, пока сервер не прислал Set-Cookie. Первый запрос уходит без заголовка Cookie.
string? sessionId = null;
var server = new IPEndPoint(IPAddress.Parse(Host), Port);

for (var i = 1; i <= visits; i++)
{
    try
    {
        // Каждый визит — новый сокет. Сессию переносит кука, а не соединение.
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.ReceiveTimeout = 5000;
        socket.SendTimeout = 5000;
        socket.Connect(server);

        SendAll(socket, Encoding.ASCII.GetBytes(BuildRequest(sessionId)));

        var response = ReadResponse(socket);
        if (!response.StatusLine.StartsWith("HTTP/1.1 200", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Запрос {i}: {response.StatusLine}");
            return 1;
        }

        if (!response.Headers.TryGetValue("X-Visit-Count", out var count))
        {
            Console.Error.WriteLine($"Запрос {i}: в ответе нет заголовка X-Visit-Count");
            return 1;
        }

        // Счётчик по заданию берётся из заголовка, а не из текста тела.
        Console.WriteLine($"Запрос {i}: X-Visit-Count = {count}");
        Console.WriteLine($"Тело: {response.Body}");

        // Запоминаем SessionID и подставим его в Cookie следующего запроса.
        if (response.Headers.TryGetValue("Set-Cookie", out var setCookie)
            && TrySessionId(setCookie, out var issued))
        {
            sessionId = issued;
            Console.WriteLine($"Set-Cookie: SessionID={sessionId}");
        }
        else if (sessionId is null)
        {
            Console.Error.WriteLine("Первый ответ не содержит Set-Cookie: SessionID=...");
            return 1;
        }

        Console.WriteLine();
        socket.Shutdown(SocketShutdown.Both);
    }
    catch (SocketException ex)
    {
        Console.Error.WriteLine($"Нет соединения с {Host}:{Port}: {ex.Message}");
        return 1;
    }
}

return 0;

// Обычный GET /visit. Строка Cookie появляется только со второго запроса.
static string BuildRequest(string? sessionId)
{
    var text = new StringBuilder();
    text.Append("GET /visit HTTP/1.1\r\n");
    text.Append($"Host: {Host}:{Port}\r\n");
    text.Append("Connection: close\r\n");
    if (sessionId is not null)
        text.Append($"Cookie: SessionID={sessionId}\r\n");
    text.Append("\r\n");
    return text.ToString();
}

// Set-Cookie может содержать атрибуты после ';', например Path=/. Берём первую пару.
static bool TrySessionId(string setCookie, out string sessionId)
{
    sessionId = "";
    var pair = setCookie.Split(';', 2)[0].Trim();
    const string prefix = "SessionID=";
    if (!pair.StartsWith(prefix, StringComparison.Ordinal))
        return false;

    sessionId = pair[prefix.Length..].Trim();
    return sessionId.Length > 0;
}

// Сначала заголовки до \r\n\r\n, затем ровно Content-Length байт тела.
static Response ReadResponse(Socket socket)
{
    var data = new MemoryStream();
    var buffer = new byte[1024];
    var headerEnd = -1;

    while (headerEnd < 0)
    {
        var read = socket.Receive(buffer, SocketFlags.None);
        if (read == 0)
            throw new IOException("Сервер закрыл соединение до конца заголовков");

        data.Write(buffer, 0, read);
        headerEnd = HeaderEnd(data.GetBuffer(), (int)data.Length);
        if (data.Length > 16 * 1024 && headerEnd < 0)
            throw new IOException("Слишком длинные заголовки");
    }

    var raw = data.ToArray();
    var head = Encoding.ASCII.GetString(raw, 0, headerEnd);
    var lines = head.Split("\r\n");
    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 1; i < lines.Length; i++)
    {
        var colon = lines[i].IndexOf(':');
        if (colon <= 0)
            continue;

        headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
    }

    var contentLength = 0;
    if (headers.TryGetValue("Content-Length", out var lengthText))
        contentLength = int.Parse(lengthText);

    // Кусок тела мог приехать в том же Receive, что и заголовки. Остальное дочитываем отдельно.
    var body = new byte[contentLength];
    var already = raw.Length - (headerEnd + 4);
    var copied = 0;
    if (already > 0)
    {
        copied = Math.Min(already, contentLength);
        Buffer.BlockCopy(raw, headerEnd + 4, body, 0, copied);
    }

    while (copied < contentLength)
    {
        var read = socket.Receive(body, copied, contentLength - copied, SocketFlags.None);
        if (read == 0)
            break;
        copied += read;
    }

    return new Response(lines[0], headers, Encoding.UTF8.GetString(body, 0, copied));
}

static int HeaderEnd(byte[] data, int length)
{
    for (var i = 0; i + 3 < length; i++)
    {
        if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            return i;
    }

    return -1;
}

// Один вызов Send не обязан отправить весь буфер.
static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}

sealed record Response(string StatusLine, Dictionary<string, string> Headers, string Body);
