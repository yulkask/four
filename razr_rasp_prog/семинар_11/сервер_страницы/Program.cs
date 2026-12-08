// Задание 1а. TFTP-сервер отдаёт не весь файл, а одну страницу.
//
// Имя в RRQ имеет вид «файл:page:номер:размер». Нумерация страниц с 1.
// Страница 1 — это байты [0, размер), страница 2 — [размер, 2*размер) и так далее.
// Если такой страницы нет, клиент получает пакет ERROR.
//
// Обычный TFTP-клиент считает передачу законченной, как только пришёл блок короче 512 байт.
// Поэтому номер страницы лежит в первом блоке, дополненном нулями ровно до 512 байт,
// а со второго блока идёт содержимое страницы. Иначе стандартный клиент сохранил бы
// только номер и не стал бы запрашивать сами данные.

using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Tftp;

var port = 6969;
var root = Path.Combine(Directory.GetCurrentDirectory(), "данные");
var timeoutMs = 2000;
var retries = 5;

if (!TryReadArgs(args, ref port, ref root, ref timeoutMs, ref retries))
    return 1;

Directory.CreateDirectory(root);
Console.WriteLine($"Каталог файлов: {Path.GetFullPath(root)}");
Console.WriteLine("Запрос: имя:page:номер:размер, например пример.txt:page:1:100");

try
{
    ServerHost.Listen(port, request => OpenPage(root, request), timeoutMs, retries);
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Не удалось занять порт {port}: {ex.Message}");
    return 1;
}

return 0;

static Session OpenPage(string root, IncomingRequest request)
{
    if (request.IsWrite)
        throw new TftpException(2, "Сервер страниц принимает только чтение (RRQ)");

    var match = Regex.Match(request.Name, @"^(?<file>.+):page:(?<page>\d+):(?<size>\d+)$");
    if (!match.Success)
        throw new TftpException(4, "Ожидалось имя:page:номер:размер");

    var page = long.Parse(match.Groups["page"].Value);
    var pageSize = long.Parse(match.Groups["size"].Value);
    if (page < 1 || pageSize < 1)
        throw new TftpException(4, "Номер страницы и размер начинаются с 1");

    var path = SafeFile(root, match.Groups["file"].Value);
    if (!File.Exists(path))
        throw new TftpException(1, "Файл не найден");

    var length = new FileInfo(path).Length;
    var offset = (page - 1) * pageSize;
    if (offset >= length)
        throw new TftpException(1, "Страница не существует");

    var count = Math.Min(pageSize, length - offset);
    var header = new byte[Packets.BlockSize];
    Encoding.ASCII.GetBytes(page.ToString()).CopyTo(header, 0);

    Console.WriteLine($"RRQ {request.Name} от {request.Remote.Address}:{request.Remote.Port}, {count} байт");
    return new PageSession(path, offset, count, header);
}

static string SafeFile(string root, string name)
{
    if (Path.IsPathRooted(name))
        throw new TftpException(2, "Нужен относительный путь");

    var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
    var full = Path.GetFullPath(Path.Combine(root, name));
    if (!full.StartsWith(fullRoot, StringComparison.Ordinal))
        throw new TftpException(2, "Запрещённый путь");
    return full;
}

static bool TryReadArgs(string[] args, ref int port, ref string root, ref int timeoutMs, ref int retries)
{
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--port":
                port = int.Parse(args[++i]);
                break;
            case "--root":
                root = args[++i];
                break;
            case "--timeout":
                timeoutMs = int.Parse(args[++i]);
                break;
            case "--retries":
                retries = int.Parse(args[++i]);
                break;
            case "--help":
            case "-h":
                Console.WriteLine("сервер_страницы [--port 6969] [--root данные] [--timeout 2000] [--retries 5]");
                return false;
            default:
                Console.Error.WriteLine($"Неизвестный аргумент: {args[i]}");
                return false;
        }
    }

    return true;
}

sealed class PageSession : Session
{
    readonly FileStream _file;
    readonly long _offset;
    readonly long _count;
    readonly byte[] _header;

    public PageSession(string path, long offset, long count, byte[] header)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _offset = offset;
        _count = count;
        _header = header;
    }

    public override bool IsWrite => false;
    public override long Total => Packets.BlockSize + _count;

    public override int Read(int logicalBlock, byte[] destination)
    {
        if (logicalBlock == 1)
        {
            _header.CopyTo(destination.AsSpan(0, Packets.BlockSize));
            return Packets.BlockSize;
        }

        var position = _offset + (long)(logicalBlock - 2) * Packets.BlockSize;
        var end = _offset + _count;
        if (position >= end)
            return 0;

        var want = (int)Math.Min(Packets.BlockSize, end - position);
        _file.Seek(position, SeekOrigin.Begin);
        var read = 0;
        while (read < want)
        {
            var n = _file.Read(destination, read, want - read);
            if (n == 0)
                break;
            read += n;
        }

        return read;
    }

    public override void Dispose() => _file.Dispose();
}
