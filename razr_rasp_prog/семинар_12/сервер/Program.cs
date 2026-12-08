// Задание 1. HTTP-счётчик сессий.
//
// Обмен идёт через System.Net.Sockets.Socket: Bind, Listen, Accept, Receive, Send.
// TcpListener и TcpClient не используются. HTTP сервер разбирает сам:
// статус, заголовки и тело пишутся в сокет байтами.
// Сессия — это не соединение, а значение Cookie: SessionID=....
// Счётчики живут в памяти процесса.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

const int Port = 9999;
const int MaxHeaderBytes = 8192; // защита от клиента, который шлёт заголовки без конца

// SessionID -> сколько раз этот клиент уже сходил на /visit.
// Словарь общий для всех соединений: сессия живёт дольше одного подключения.
var visits = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

// Потоковый сокет IPv4. HTTP едет поверх такого сокета, но слушаем мы его сами.
var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
try
{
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

Console.WriteLine($"HTTP-счётчик слушает localhost:{Port}, путь GET /visit. Остановка: Ctrl+C.");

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
    // Отдельный поток на соединение, чтобы следующий Accept не ждал конца текущего запроса.
    new Thread(() => Serve(client, remote, visits)) { IsBackground = true }.Start();
}

listener.Dispose();
Console.WriteLine("Сервер остановлен.");
return 0;

static void Serve(Socket client, EndPoint? remote, ConcurrentDictionary<string, int> visits)
{
    try
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;

            // GET без тела: достаточно строки запроса и заголовков до пустой строки.
            if (!TryReadHeaders(client, out var head))
                return;

            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !TryParseRequest(lines[0], out var method, out var path))
            {
                WriteResponse(client, 400, "Bad Request", null, "Bad request");
                return;
            }

            // Счётчик ведётся только для GET /visit.
            if (method != "GET" || path != "/visit")
            {
                WriteResponse(client, 404, "Not Found", null, "Not found");
                Console.WriteLine($"{remote}: {method} {path} -> 404");
                return;
            }

            var headers = ParseHeaders(lines.Skip(1));
            headers.TryGetValue("Cookie", out var cookie);
            var known = TrySessionId(cookie, out var sessionId);

            int count;
            string? setCookie = null;
            if (!known)
            {
                // Куки нет: новый идентификатор, счётчик сразу 1, клиенту отдаём Set-Cookie.
                sessionId = NewSessionId(visits);
                count = 1;
                setCookie = "SessionID=" + sessionId;
            }
            else
            {
                // Кука есть: находим счётчик этой сессии и увеличиваем на 1.
                // Если сервер перезапускали и такого ID уже нет в памяти, счётчик начинается с 1.
                count = visits.AddOrUpdate(sessionId, 1, static (_, current) => current + 1);
            }

            var body = $"Your visit count: {count}";
            WriteResponse(client, 200, "OK", Headers(count, setCookie), body);
            Console.WriteLine($"{remote}: SessionID={sessionId}, счётчик {count}{(known ? "" : " (новая сессия)")}");
            client.Shutdown(SocketShutdown.Both);
        }
    }
    catch (IOException ex)
    {
        Console.WriteLine($"{remote}: соединение прервано: {ex.Message}");
    }
    catch (SocketException ex)
    {
        Console.WriteLine($"{remote}: соединение прервано: {ex.Message}");
    }
}

// X-Visit-Count есть в каждом ответе. Set-Cookie — только когда сессию только что создали.
static (string Name, string Value)[] Headers(int count, string? setCookie)
{
    var list = new List<(string, string)>
    {
        ("Content-Type", "text/plain; charset=utf-8"),
        ("X-Visit-Count", count.ToString()),
    };
    if (setCookie is not null)
        list.Add(("Set-Cookie", setCookie));
    return list.ToArray();
}

// Случайное пятизначное число. TryAdd не даёт двум новым клиентам получить один и тот же ID.
static string NewSessionId(ConcurrentDictionary<string, int> visits)
{
    while (true)
    {
        var id = Random.Shared.Next(10000, 100000).ToString();
        if (visits.TryAdd(id, 1))
            return id;
    }
}

// В Cookie может быть несколько пар через ';'. Нужна именно SessionID=XXXXX.
static bool TrySessionId(string? cookie, out string sessionId)
{
    sessionId = "";
    if (string.IsNullOrWhiteSpace(cookie))
        return false;

    foreach (var part in cookie.Split(';'))
    {
        var piece = part.Trim();
        const string prefix = "SessionID=";
        if (!piece.StartsWith(prefix, StringComparison.Ordinal))
            continue;

        var id = piece[prefix.Length..].Trim();
        if (id.Length is 0 or > 64)
            return false;
        if (!id.All(static c => char.IsAsciiLetterOrDigit(c)))
            return false;

        sessionId = id;
        return true;
    }

    return false;
}

// Строка запроса: «GET /visit HTTP/1.1». Знак '?' и то, что после него, к пути не относится.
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
        if (headers.TryGetValue(name, out var existing))
            headers[name] = existing + "; " + value;
        else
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

static int HeaderEnd(byte[] data, int length)
{
    for (var i = 0; i + 3 < length; i++)
    {
        if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
            return i;
    }

    return -1;
}

// Ответ: статус, заголовки, пустая строка, тело. Send может отдать не всё сразу, поэтому шлём в цикле.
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

    text.Append($"Content-Length: {bodyBytes.Length}\r\n");
    text.Append("Connection: close\r\n");
    text.Append("\r\n");

    SendAll(socket, Encoding.ASCII.GetBytes(text.ToString()));
    SendAll(socket, bodyBytes);
}

static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}
