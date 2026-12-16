// Задание 4. HTTP-Шифровальщик.
//
// Обмен идёт через System.Net.Sockets.Socket: Bind, Listen, Accept, Receive, Send.
// Сервер слушает порт 7777 и принимает POST /encode.
// Алгоритм и ключ приходят в заголовках, сам текст — в теле запроса:
//   X-Encoding-Algorithm: reverse или shift
//   X-Shift-Key: целое число, обязательно только для shift
// reverse переворачивает строку («abc» → «cba»).
// shift — шифр Цезаря: сдвигает только буквы латинского алфавита.
// Ответ 200 OK: тело — преобразованный текст, заголовок X-Original-Length — длина исходного.
// Нет алгоритма, алгоритм неизвестен или у shift нет ключа — 400 Bad Request.

using System.Net;
using System.Net.Sockets;
using System.Text;

const int Port = 7777;
const int MaxHeaderBytes = 8192; // защита от клиента, который шлёт заголовки без конца
const int MaxBodyBytes = 1024 * 1024;

var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
try
{
    // Только localhost: клиент по заданию ходит на 127.0.0.1:7777.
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

Console.WriteLine($"HTTP-шифровальщик слушает localhost:{Port}, путь POST /encode. Остановка: Ctrl+C.");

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
    new Thread(() => Serve(client, remote)) { IsBackground = true }.Start();
}

listener.Dispose();
Console.WriteLine("Сервер остановлен.");
return 0;

static void Serve(Socket client, EndPoint? remote)
{
    try
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;

            if (!TryReadRequest(client, out var head, out var bodyBytes))
                return;

            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !TryParseRequest(lines[0], out var method, out var path))
            {
                WriteResponse(client, 400, "Bad Request", null, "Не удалось разобрать строку запроса.");
                return;
            }

            var headers = ParseHeaders(lines.Skip(1));
            Console.WriteLine($"{remote} {method} {path} ({bodyBytes.Length} байт)");

            if (!string.Equals(method, "POST", StringComparison.Ordinal))
            {
                WriteResponse(client, 405, "Method Not Allowed", null, "Нужен метод POST.");
                return;
            }

            if (!string.Equals(path, "/encode", StringComparison.Ordinal))
            {
                WriteResponse(client, 404, "Not Found", null, "Текст кодируется по пути /encode.");
                return;
            }

            // Метаинформация только в заголовках. Нет алгоритма или он неизвестен — 400.
            if (!headers.TryGetValue("X-Encoding-Algorithm", out var algorithm) || algorithm.Length == 0)
            {
                WriteResponse(client, 400, "Bad Request", null, "Заголовок X-Encoding-Algorithm отсутствует.");
                return;
            }

            algorithm = algorithm.Trim().ToLowerInvariant();
            var text = Encoding.UTF8.GetString(bodyBytes);
            string encoded;

            if (algorithm == "reverse")
            {
                encoded = Reverse(text);
            }
            else if (algorithm == "shift")
            {
                // Для Цезаря ключ обязателен. Без него или не числом — 400.
                if (!headers.TryGetValue("X-Shift-Key", out var keyText) || keyText.Length == 0)
                {
                    WriteResponse(client, 400, "Bad Request", null, "Для алгоритма shift нужен заголовок X-Shift-Key.");
                    return;
                }

                if (!int.TryParse(keyText.Trim(), out var key))
                {
                    WriteResponse(client, 400, "Bad Request", null, "X-Shift-Key должен быть целым числом.");
                    return;
                }

                encoded = Shift(text, key);
            }
            else
            {
                WriteResponse(
                    client,
                    400,
                    "Bad Request",
                    null,
                    "Неизвестный алгоритм. Допустимо: reverse или shift.");
                return;
            }

            WriteResponse(
                client,
                200,
                "OK",
                [("X-Original-Length", text.Length.ToString())],
                encoded);

            Console.WriteLine($"  алгоритм={algorithm} длина={text.Length}");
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

// «abc» → «cba». Символы не меняются, меняется только их порядок.
static string Reverse(string text)
{
    var chars = text.ToCharArray();
    Array.Reverse(chars);
    return new string(chars);
}

// Шифр Цезаря. Сдвигаются только A–Z и a–z, регистр сохраняется.
// Пробелы, цифры и другие алфавиты остаются на месте.
static string Shift(string text, int key)
{
    var chars = text.ToCharArray();
    for (var i = 0; i < chars.Length; i++)
        chars[i] = ShiftLetter(chars[i], key);
    return new string(chars);
}

static char ShiftLetter(char c, int key)
{
    if (c is >= 'a' and <= 'z')
        return (char)('a' + Mod(c - 'a' + key, 26));
    if (c is >= 'A' and <= 'Z')
        return (char)('A' + Mod(c - 'A' + key, 26));
    return c;
}

// Остаток от деления, который не уходит в минус. Нужен для отрицательного ключа.
static int Mod(int value, int modulo)
{
    var remainder = value % modulo;
    return remainder < 0 ? remainder + modulo : remainder;
}

// Строка запроса: «POST /encode HTTP/1.1». Знак '?' и то, что после него, к пути не относится.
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

// Сначала заголовки до \r\n\r\n, затем ровно Content-Length байт тела.
// Receive может вернуть заголовки и кусок тела одним куском.
static bool TryReadRequest(Socket socket, out string head, out byte[] body)
{
    head = "";
    body = [];
    var data = new MemoryStream();
    var buffer = new byte[1024];
    var headerEnd = -1;

    while (headerEnd < 0)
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
        headerEnd = HeaderEnd(data.GetBuffer(), (int)data.Length);
        if (data.Length > MaxHeaderBytes && headerEnd < 0)
            return false;
    }

    var raw = data.ToArray();
    head = Encoding.ASCII.GetString(raw, 0, headerEnd);

    var headers = ParseHeaders(head.Split("\r\n").Skip(1));
    var contentLength = 0;
    if (headers.TryGetValue("Content-Length", out var lengthText)
        && (!int.TryParse(lengthText, out contentLength) || contentLength < 0 || contentLength > MaxBodyBytes))
    {
        return false;
    }

    body = new byte[contentLength];
    var already = raw.Length - (headerEnd + 4);
    var copied = 0;
    if (already > 0 && contentLength > 0)
    {
        copied = Math.Min(already, contentLength);
        Buffer.BlockCopy(raw, headerEnd + 4, body, 0, copied);
    }

    while (copied < contentLength)
    {
        int read;
        try
        {
            read = socket.Receive(body, copied, contentLength - copied, SocketFlags.None);
        }
        catch (SocketException)
        {
            return false;
        }

        if (read == 0)
            return false;

        copied += read;
    }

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
