// Задание 4. Клиент HTTP-Шифровальщика.
//
// Подключение через Socket.Connect. Строка HTTP-запроса собирается вручную,
// без HttpClient и других HTTP-библиотек.
// Алгоритм и ключ уходят в заголовках, текст — в теле:
//   X-Encoding-Algorithm: reverse или shift
//   X-Shift-Key: число, только для shift
// Ответ разбирается из сырых байт. Преобразованный текст — тело,
// исходная длина — заголовок X-Original-Length.
//
// Один запрос:  dotnet run --project клиент -- reverse "abc"
//               dotnet run --project клиент -- shift 3 "Hello"
// Без аргументов программа спрашивает текст, алгоритм и ключ.

using System.Net;
using System.Net.Sockets;
using System.Text;

const string Host = "127.0.0.1";
const int Port = 7777;

if (args.Length > 0)
{
    if (!TryArgs(args, out var algorithm, out var key, out var text))
        return 1;

    return Encode(algorithm, key, text) ? 0 : 1;
}

// Без аргументов параметры читаются с клавиатуры. Пустой текст завершает программу.
Console.WriteLine("Алгоритм: reverse или shift. Для shift нужен целый ключ. Пустой текст — выход.");
while (true)
{
    Console.Write("Текст: ");
    var text = Console.ReadLine();
    if (string.IsNullOrEmpty(text))
        return 0;

    Console.Write("Алгоритм (reverse/shift): ");
    var algorithm = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
    int? key = null;
    if (algorithm == "shift")
    {
        Console.Write("Ключ: ");
        if (!int.TryParse((Console.ReadLine() ?? "").Trim(), out var parsed))
        {
            Console.Error.WriteLine("Ключ должен быть целым числом.");
            continue;
        }

        key = parsed;
    }

    Encode(algorithm, key, text);
    Console.WriteLine();
}

static bool TryArgs(string[] args, out string algorithm, out int? key, out string text)
{
    algorithm = "";
    key = null;
    text = "";

    if (args.Length == 2 && args[0].Equals("reverse", StringComparison.OrdinalIgnoreCase))
    {
        algorithm = "reverse";
        text = args[1];
        return true;
    }

    if (args.Length == 3
        && args[0].Equals("shift", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(args[1], out var parsed))
    {
        algorithm = "shift";
        key = parsed;
        text = args[2];
        return true;
    }

    Console.Error.WriteLine("Использование:");
    Console.Error.WriteLine("  dotnet run --project клиент -- reverse \"текст\"");
    Console.Error.WriteLine("  dotnet run --project клиент -- shift <ключ> \"текст\"");
    return false;
}

// Один запрос: собрать заголовки и тело, отправить, разобрать ответ.
static bool Encode(string algorithm, int? key, string text)
{
    algorithm = algorithm.Trim().ToLowerInvariant();
    if (algorithm is not ("reverse" or "shift"))
    {
        Console.Error.WriteLine("Алгоритм должен быть reverse или shift.");
        return false;
    }

    if (algorithm == "shift" && key is null)
    {
        Console.Error.WriteLine("Для shift нужен ключ.");
        return false;
    }

    var server = new IPEndPoint(IPAddress.Parse(Host), Port);
    try
    {
        // Каждый запрос — новый сокет. TcpClient и HttpClient не используются.
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.ReceiveTimeout = 5000;
        socket.SendTimeout = 5000;
        socket.Connect(server);

        // Заголовки — ASCII, тело текста — байты UTF-8. Content-Length считает байты.
        var body = Encoding.UTF8.GetBytes(text);
        SendAll(socket, Encoding.ASCII.GetBytes(BuildHeaders(algorithm, key, body.Length)));
        SendAll(socket, body);

        var response = ReadResponse(socket);
        socket.Shutdown(SocketShutdown.Both);

        if (!response.StatusLine.StartsWith("HTTP/1.1 200", StringComparison.Ordinal))
        {
            Console.Error.WriteLine(response.StatusLine);
            if (response.Body.Length > 0)
                Console.Error.WriteLine(response.Body);
            return false;
        }

        // Длину берём из заголовка, а не считаем сами по отправленной строке.
        if (!response.Headers.TryGetValue("X-Original-Length", out var length))
        {
            Console.Error.WriteLine("В ответе нет заголовка X-Original-Length.");
            return false;
        }

        Console.WriteLine($"Результат: {response.Body}");
        Console.WriteLine($"Исходная длина: {length}");
        return true;
    }
    catch (SocketException ex)
    {
        Console.Error.WriteLine($"Нет соединения с {Host}:{Port}: {ex.Message}");
        return false;
    }
    catch (IOException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return false;
    }
}

// POST /encode. Алгоритм и ключ — заголовки, текст в запрос ещё не входит.
static string BuildHeaders(string algorithm, int? key, int contentLength)
{
    var text = new StringBuilder();
    text.Append("POST /encode HTTP/1.1\r\n");
    text.Append($"Host: {Host}:{Port}\r\n");
    text.Append($"X-Encoding-Algorithm: {algorithm}\r\n");
    if (algorithm == "shift" && key is not null)
        text.Append($"X-Shift-Key: {key}\r\n");
    text.Append("Content-Type: text/plain; charset=utf-8\r\n");
    text.Append($"Content-Length: {contentLength}\r\n");
    text.Append("Connection: close\r\n");
    text.Append("\r\n");
    return text.ToString();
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

// Один вызов Send не обязан отправить весь буфер.
static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}

// Разобранный ответ: первая строка статуса, заголовки и текст тела.
sealed record Response(string StatusLine, Dictionary<string, string> Headers, string Body);
