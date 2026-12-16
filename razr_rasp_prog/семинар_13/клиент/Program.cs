// Задание 3. Клиент HTTP-Камень, Ножницы, Бумага.
//
// Подключение через Socket.Connect. Строка HTTP-запроса собирается вручную,
// без HttpClient и других HTTP-библиотек. Ход уходит в заголовке X-Player-Move.
// Ответ читается байтами из сокета и разбирается: статус, заголовки, тело.
// Ход сервера и итог берутся из заголовков X-Server-Move и X-Result.
//
// Один ход:  dotnet run --project клиент -- paper
// Без аргумента программа спрашивает ход, пока не введена пустая строка.

using System.Net;
using System.Net.Sockets;
using System.Text;

const string Host = "127.0.0.1";
const int Port = 8888;

// Те же три хода, что принимает сервер. Всё остальное даже не отправляем.
var allowed = new HashSet<string>(StringComparer.Ordinal) { "rock", "scissors", "paper" };

// Аргументы командной строки — готовые ходы, по одному запросу на каждый.
if (args.Length > 0)
{
    foreach (var arg in args)
    {
        if (!Play(arg, allowed))
            return 1;
    }

    return 0;
}

// Без аргументов ход читается с клавиатуры. Пустая строка завершает программу.
Console.WriteLine("Ход: rock, scissors или paper. Пустая строка — выход.");
while (true)
{
    Console.Write("Ваш ход: ");
    var line = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(line))
        return 0;

    Play(line.Trim(), allowed);
}

// Одна партия: собрать запрос, отправить, разобрать ответ и напечатать итог.
static bool Play(string move, HashSet<string> allowed)
{
    move = move.Trim().ToLowerInvariant();
    if (!allowed.Contains(move))
    {
        Console.Error.WriteLine($"Неизвестный ход «{move}». Допустимо: rock, scissors, paper.");
        return false;
    }

    var server = new IPEndPoint(IPAddress.Parse(Host), Port);
    try
    {
        // Каждая партия — новый сокет. TcpClient и HttpClient не используются.
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.ReceiveTimeout = 5000;
        socket.SendTimeout = 5000;
        socket.Connect(server);

        // Строка запроса собирается вручную и уходит байтами через Send.
        SendAll(socket, Encoding.ASCII.GetBytes(BuildRequest(move)));
        var response = ReadResponse(socket);
        socket.Shutdown(SocketShutdown.Both);

        if (!response.StatusLine.StartsWith("HTTP/1.1 200", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"{response.StatusLine}");
            if (response.Body.Length > 0)
                Console.Error.WriteLine(response.Body);
            return false;
        }

        // Итог по заданию лежит в заголовках, тело только подтверждает, что партия сыграна.
        if (!response.Headers.TryGetValue("X-Server-Move", out var serverMove)
            || !response.Headers.TryGetValue("X-Result", out var result))
        {
            Console.Error.WriteLine("В ответе нет заголовков X-Server-Move и X-Result.");
            return false;
        }

        // win/lose/draw с сервера переводим в текст для экрана.
        var verdict = result switch
        {
            "win" => "Вы победили!",
            "lose" => "Вы проиграли.",
            "draw" => "Ничья.",
            _ => result
        };

        Console.WriteLine($"Ваш ход: {move}. Ход сервера: {serverMove}. Результат: {verdict}");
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

// POST /play. Ход только в заголовке, тела у запроса нет.
static string BuildRequest(string move)
{
    var text = new StringBuilder();
    text.Append("POST /play HTTP/1.1\r\n");
    text.Append($"Host: {Host}:{Port}\r\n");
    text.Append($"X-Player-Move: {move}\r\n");
    text.Append("Content-Length: 0\r\n");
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
