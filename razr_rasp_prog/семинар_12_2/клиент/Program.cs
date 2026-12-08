// Задание 2. Клиент HTTP-файлового инспектора.
//
// Консоль: LIST и INFO имя. Каждая команда открывает свой сокет к localhost:5555.
// LIST читает имена из заголовка X-File-List.
// INFO читает размер и число строк из заголовков, а текст — из тела ответа.
// Ответ 404 печатается и не обрывает сеанс.

using System.Net;
using System.Net.Sockets;
using System.Text;

const string Host = "127.0.0.1";
const int Port = 5555;

var server = new IPEndPoint(IPAddress.Parse(Host), Port);

Console.WriteLine($"Сервер {Host}:{Port}");
Console.WriteLine("Команды: LIST, INFO имя_файла, EXIT");

while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    if (line is null)
        break;

    line = line.Trim();
    if (line.Length == 0)
        continue;

    if (line.Equals("EXIT", StringComparison.OrdinalIgnoreCase)
        || line.Equals("выход", StringComparison.OrdinalIgnoreCase))
        break;

    try
    {
        if (line.Equals("LIST", StringComparison.OrdinalIgnoreCase))
            List(server);
        else if (line.StartsWith("INFO ", StringComparison.OrdinalIgnoreCase))
            Info(server, line["INFO ".Length..].Trim());
        else
            Console.WriteLine("Неизвестная команда. Нужны LIST, INFO имя_файла или EXIT.");
    }
    catch (SocketException ex)
    {
        Console.WriteLine($"Нет соединения с {Host}:{Port}: {ex.Message}");
    }
    catch (IOException ex)
    {
        Console.WriteLine($"Ответ оборвался: {ex.Message}");
    }
}

return 0;

static void List(IPEndPoint server)
{
    var response = Exchange(server, "GET /list HTTP/1.1\r\n");
    if (!Ok(response))
        return;

    if (!response.Headers.TryGetValue("X-File-List", out var header))
    {
        Console.WriteLine("В ответе нет заголовка X-File-List");
        return;
    }

    var names = header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (names.Length == 0)
    {
        Console.WriteLine("Папка data пуста.");
        return;
    }

    foreach (var name in names)
        Console.WriteLine(name);
}

static void Info(IPEndPoint server, string name)
{
    if (name.Length == 0)
    {
        Console.WriteLine("Нужно имя файла: INFO имя_файла");
        return;
    }

    var query = Uri.EscapeDataString(name);
    var response = Exchange(server, $"GET /file?name={query} HTTP/1.1\r\n");
    if (!Ok(response))
        return;

    if (!response.Headers.TryGetValue("X-File-Size", out var size)
        || !response.Headers.TryGetValue("X-Line-Count", out var lines))
    {
        Console.WriteLine("В ответе нет X-File-Size или X-Line-Count");
        return;
    }

    Console.WriteLine($"Размер: {size} байт");
    Console.WriteLine($"Строк: {lines}");
    Console.WriteLine(response.Body);
}

// 404 и любой другой статус показываем и остаёмся в консоли.
static bool Ok(Response response)
{
    if (response.StatusLine.StartsWith("HTTP/1.1 200", StringComparison.Ordinal))
        return true;

    Console.WriteLine(response.StatusLine);
    if (response.Body.Length > 0)
        Console.WriteLine(response.Body);
    return false;
}

static Response Exchange(IPEndPoint server, string requestLine)
{
    using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    socket.ReceiveTimeout = 5000;
    socket.SendTimeout = 5000;
    socket.Connect(server);

    var request = new StringBuilder();
    request.Append(requestLine);
    request.Append($"Host: {Host}:{Port}\r\n");
    request.Append("Connection: close\r\n");
    request.Append("\r\n");
    SendAll(socket, Encoding.ASCII.GetBytes(request.ToString()));

    var response = ReadResponse(socket);
    socket.Shutdown(SocketShutdown.Both);
    return response;
}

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
        if (data.Length > 1024 * 1024 && headerEnd < 0)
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

static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}

sealed record Response(string StatusLine, Dictionary<string, string> Headers, string Body);
