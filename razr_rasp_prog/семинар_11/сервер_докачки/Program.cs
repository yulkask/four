// Задание 2, сторона сервера. Обычный TFTP (RRQ и WRQ) плюс докачка.
//
// В секции опций (RFC 2347) используются два имени:
//   tsize  — размер всего файла в байтах (RFC 2349).
//            Чтение: клиент шлёт 0 и просит сервер назвать размер.
//            Запись: клиент шлёт длину своего файла.
//   blkoff — сколько полных блоков по 512 байт уже лежит у принимающей стороны.
//            Чтение: клиент сообщает, сколько успел сохранить.
//            Запись: сервер сообщает, сколько уже есть в .part.
//
// Недописанный файл хранится рядом как «имя.part», ожидаемый размер — в «имя.part.meta».
// Пока tsize тот же, передача продолжается со следующего блока. Если размер изменился,
// .part выбрасывается и файл начинается заново. Обрыв (таймаут или ERROR) .part не удаляет.

using System.Collections.Concurrent;
using System.Net.Sockets;
using Tftp;

var port = 6969;
var root = Path.Combine(Directory.GetCurrentDirectory(), "файлы");
var timeoutMs = 2000;
var retries = 5;
var quiet = false;

if (!TryReadArgs(args, ref port, ref root, ref timeoutMs, ref retries, ref quiet))
    return 1;

Directory.CreateDirectory(root);
Console.WriteLine($"Каталог файлов: {Path.GetFullPath(root)}");
Console.WriteLine("Докачка: опции tsize (размер файла) и blkoff (сколько блоков по 512 байт уже передано).");

try
{
    ServerHost.Listen(port, request => Open(root, request, quiet), timeoutMs, retries);
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Не удалось занять порт {port}: {ex.Message}");
    return 1;
}

return 0;

static Session Open(string root, IncomingRequest request, bool quiet)
{
    var path = SafeFile(root, request.Name);
    Console.WriteLine($"{(request.IsWrite ? "WRQ" : "RRQ")} {request.Name} от {request.Remote.Address}:{request.Remote.Port}");
    var session = request.IsWrite
        ? (Session)WriteSession.Open(path, request)
        : ReadSession.Open(path, request);
    if (!quiet)
        session.Progress = (done, total) => ConsoleBar.Draw(request.Name, done, total);
    return session;
}

static string SafeFile(string root, string name)
{
    if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name))
        throw new TftpException(2, "Нужен относительный путь");

    var fullRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
    var normalized = name.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
    var full = Path.GetFullPath(Path.Combine(root, normalized));
    if (!full.StartsWith(fullRoot, StringComparison.Ordinal))
        throw new TftpException(2, "Запрещённый путь");
    return full;
}

static bool TryReadArgs(
    string[] args,
    ref int port,
    ref string root,
    ref int timeoutMs,
    ref int retries,
    ref bool quiet)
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
            case "--quiet":
                quiet = true;
                break;
            case "--help":
            case "-h":
                Console.WriteLine("сервер_докачки [--port 6969] [--root файлы] [--timeout 2000] [--retries 5] [--quiet]");
                return false;
            default:
                Console.Error.WriteLine($"Неизвестный аргумент: {args[i]}");
                return false;
        }
    }

    return true;
}

static class PathGate
{
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    public static IDisposable Acquire(string path)
    {
        var gate = Gates.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        return new Releaser(gate);
    }

    sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}

static class Meta
{
    public static string Part(string path) => path + ".part";
    public static string Info(string path) => path + ".part.meta";

    public static long? ReadTsize(string path)
    {
        if (!File.Exists(path))
            return null;
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith("tsize=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(6), out var value))
                return value;
        }

        return null;
    }

    public static void WriteTsize(string path, long tsize) =>
        File.WriteAllText(path, $"tsize={tsize}\n");
}

sealed class ReadSession : Session
{
    readonly FileStream _file;
    readonly long _length;

    ReadSession(FileStream file, long length, int blkoff, Dictionary<string, string> options)
    {
        _file = file;
        _length = length;
        FirstBlock = blkoff + 1;
        Options = options;
    }

    public override bool IsWrite => false;
    public override int FirstBlock { get; }
    public override long Total => _length;
    public override IReadOnlyDictionary<string, string> Options { get; }

    public static ReadSession Open(string path, IncomingRequest request)
    {
        if (!File.Exists(path))
            throw new TftpException(1, "Файл не найден");

        var length = new FileInfo(path).Length;
        var blkoff = 0;
        var resume = request.Options.ContainsKey("tsize") || request.Options.ContainsKey("blkoff");
        if (request.Options.TryGetValue("blkoff", out var text))
        {
            if (!int.TryParse(text, out blkoff) || blkoff < 0)
                throw new TftpException(4, "Некорректный blkoff");
            // Файл мог стать короче. Сообщаем новый tsize и начинаем с нуля,
            // чтобы клиент сравнил размер и выбросил старый .part.
            if ((long)blkoff * Packets.BlockSize > length)
                blkoff = 0;
        }

        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (resume)
        {
            options["tsize"] = length.ToString();
            options["blkoff"] = blkoff.ToString();
        }

        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new ReadSession(file, length, blkoff, options);
    }

    public override int Read(int logicalBlock, byte[] destination)
    {
        var position = (long)(logicalBlock - 1) * Packets.BlockSize;
        if (position >= _length)
            return 0;

        var want = (int)Math.Min(Packets.BlockSize, _length - position);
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

sealed class WriteSession : Session
{
    readonly string _finalPath;
    readonly string? _part;
    readonly string? _meta;
    readonly long _tsize;
    readonly IDisposable _gate;
    FileStream? _stream;
    int _expected;
    bool _settled;
    long _length;

    WriteSession(
        string finalPath,
        string? part,
        string? meta,
        long tsize,
        int blkoff,
        FileStream stream,
        Dictionary<string, string> options,
        IDisposable gate)
    {
        _finalPath = finalPath;
        _part = part;
        _meta = meta;
        _tsize = tsize;
        _stream = stream;
        _expected = blkoff + 1;
        _gate = gate;
        FirstBlock = blkoff + 1;
        Options = options;
        Total = tsize;
    }

    public override bool IsWrite => true;
    public override int FirstBlock { get; }
    public override long Total { get; }
    public override IReadOnlyDictionary<string, string> Options { get; }

    public static WriteSession Open(string path, IncomingRequest request)
    {
        var gate = PathGate.Acquire(path);
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var hasTsize = request.Options.TryGetValue("tsize", out var text) &&
                           long.TryParse(text, out var parsed) &&
                           parsed >= 0;
            long tsize = hasTsize ? long.Parse(request.Options["tsize"]) : -1;

            if (!hasTsize)
            {
                var direct = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                return new WriteSession(path, null, null, -1, 0, direct, new Dictionary<string, string>(), gate);
            }

            var part = Meta.Part(path);
            var meta = Meta.Info(path);
            var saved = Meta.ReadTsize(meta);
            var blkoff = 0;
            if (saved == tsize && File.Exists(part))
            {
                var current = new FileInfo(part).Length;
                blkoff = (int)(current / Packets.BlockSize);
            }
            else
            {
                if (File.Exists(part))
                    File.Delete(part);
                if (File.Exists(meta))
                    File.Delete(meta);
            }

            Meta.WriteTsize(meta, tsize);
            var stream = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            stream.SetLength((long)blkoff * Packets.BlockSize);
            stream.Seek(0, SeekOrigin.End);

            var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["tsize"] = tsize.ToString(),
                ["blkoff"] = blkoff.ToString()
            };
            return new WriteSession(path, part, meta, tsize, blkoff, stream, options, gate);
        }
        catch
        {
            gate.Dispose();
            throw;
        }
    }

    public override void Write(int logicalBlock, ReadOnlySpan<byte> data)
    {
        if (_stream is null)
            throw new TftpException(0, "Передача уже закрыта");
        if (logicalBlock != _expected)
            throw new TftpException(0, "Блок пришёл не по порядку");
        if (_tsize >= 0 && _stream.Position + data.Length > _tsize)
            throw new TftpException(0, "Данные длиннее заявленного tsize");

        _stream.Write(data);
        _stream.Flush(true);
        _expected++;
    }

    public override void Complete()
    {
        if (_settled)
            return;

        CloseStream();
        if (_tsize >= 0 && _length != _tsize)
            throw new TftpException(0, "Размер файла не совпал с tsize");

        if (_part is not null)
        {
            File.Move(_part, _finalPath, overwrite: true);
            if (_meta is not null && File.Exists(_meta))
                File.Delete(_meta);
        }

        _settled = true;
    }

    public override void Fail()
    {
        if (_settled)
            return;
        CloseStream();
        _settled = true;
    }

    public override void Dispose()
    {
        try
        {
            if (!_settled)
                Fail();
        }
        finally
        {
            _gate.Dispose();
        }
    }

    void CloseStream()
    {
        if (_stream is null)
            return;
        _stream.Flush(true);
        _length = _stream.Length;
        _stream.Dispose();
        _stream = null;
    }
}
