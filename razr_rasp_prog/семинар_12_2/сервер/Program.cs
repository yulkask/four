// Задание 2. HTTP-файловый инспектор.
//
// Обмен через Socket: Bind, Listen, Accept, Receive, Send.
// Папка data лежит рядом с исполняемым файлом.
// GET /list отдаёт имена файлов в заголовке X-File-List.
// GET /file?name=... отдаёт размер, число строк и само содержимое.

using System.Net;
using System.Net.Sockets;
using System.Text;

const int Port = 5555;
const int MaxHeaderBytes = 8192;

var dataDir = Path.Combine(AppContext.BaseDirectory, "data");
Directory.CreateDirectory(dataDir);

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

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    listener.Close();
};

Console.WriteLine($"Папка файлов: {Path.GetFullPath(dataDir)}");
Console.WriteLine($"Инспектор слушает localhost:{Port}. Остановка: Ctrl+C.");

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
    new Thread(() => Serve(client, remote, dataDir)) { IsBackground = true }.Start();
}

listener.Dispose();
Console.WriteLine("Сервер остановлен.");
return 0;

static void Serve(Socket client, EndPoint? remote, string dataDir)
{
    try
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;

            if (!TryReadHeaders(client, out var head))
                return;

            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !TryParseRequest(lines[0], out var method, out var path, out var query))
            {
                WriteResponse(client, 400, "Bad Request", null, "Bad request"u8.ToArray());
                return;
            }

            if (method == "GET" && path == "/list")
            {
                // Имена через запятую. Тело только подсказывает, где смотреть список.
                var names = Directory.GetFiles(dataDir)
                    .Select(Path.GetFileName)
                    .Where(static name => name is not null)
                    .Cast<string>()
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                var list = string.Join(",", names);
                WriteResponse(client, 200, "OK", [("X-File-List", list)], "Use X-File-List header"u8.ToArray());
                Console.WriteLine($"{remote}: GET /list -> {names.Length} файл(ов)");
            }
            else if (method == "GET" && path == "/file")
            {
                var name = QueryValue(query, "name");
                var full = name is null ? null : SafeFile(dataDir, name);
                if (full is null || !File.Exists(full))
                {
                    WriteResponse(client, 404, "Not Found", null, "Not Found"u8.ToArray());
                    Console.WriteLine($"{remote}: GET /file?name={name} -> 404");
                    return;
                }

                var bytes = File.ReadAllBytes(full);
                var lineCount = File.ReadAllLines(full).Length;
                WriteResponse(client, 200, "OK",
                [
                    ("X-File-Size", bytes.Length.ToString()),
                    ("X-Line-Count", lineCount.ToString()),
                ], bytes);
                Console.WriteLine($"{remote}: GET /file?name={name} -> {bytes.Length} байт, {lineCount} строк");
            }
            else
            {
                // Любой другой путь, в том числе не GET.
                WriteResponse(client, 404, "Not Found", null, "Not Found"u8.ToArray());
                Console.WriteLine($"{remote}: {method} {path} -> 404");
            }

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

// Имя из query не должно выводить за пределы папки data.
static string? SafeFile(string dataDir, string name)
{
    if (name.Length is 0 or > 255)
        return null;
    if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Contains("..", StringComparison.Ordinal))
        return null;

    var root = Path.GetFullPath(dataDir) + Path.DirectorySeparatorChar;
    var full = Path.GetFullPath(Path.Combine(dataDir, name));
    if (!full.StartsWith(root, StringComparison.Ordinal))
        return null;
    return full;
}

static string? QueryValue(string query, string key)
{
    foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
    {
        var eq = part.IndexOf('=');
        if (eq <= 0)
            continue;
        if (!part[..eq].Equals(key, StringComparison.Ordinal))
            continue;

        return Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
    }

    return null;
}

static bool TryParseRequest(string requestLine, out string method, out string path, out string query)
{
    method = "";
    path = "";
    query = "";
    var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length < 2)
        return false;

    method = parts[0];
    var raw = parts[1];
    var mark = raw.IndexOf('?');
    if (mark >= 0)
    {
        path = raw[..mark];
        query = raw[(mark + 1)..];
    }
    else
    {
        path = raw;
    }

    return path.Length > 0;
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

static void WriteResponse(Socket socket, int status, string reason, (string Name, string Value)[]? headers, byte[] body)
{
    var text = new StringBuilder();
    text.Append($"HTTP/1.1 {status} {reason}\r\n");
    text.Append("Content-Type: text/plain; charset=utf-8\r\n");
    if (headers is not null)
    {
        foreach (var (name, value) in headers)
            text.Append($"{name}: {value}\r\n");
    }

    text.Append($"Content-Length: {body.Length}\r\n");
    text.Append("Connection: close\r\n");
    text.Append("\r\n");

    SendAll(socket, Encoding.ASCII.GetBytes(text.ToString()));
    SendAll(socket, body);
}

static void SendAll(Socket socket, byte[] data)
{
    var sent = 0;
    while (sent < data.Length)
        sent += socket.Send(data, sent, data.Length - sent, SocketFlags.None);
}
