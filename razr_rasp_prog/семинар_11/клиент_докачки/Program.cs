// Задание 2, сторона клиента. Тот же смысл опций, что у сервера:
//   tsize  — полный размер файла;
//   blkoff — число уже полученных блоков по 512 байт.
//
// Команды:
//   прочитать хост удалённый локальный     обычный RRQ без опций (задания 1а и 1б, стандартный клиент)
//   get хост удалённый локальный           скачать с докачкой
//   put хост локальный удалённый           отправить с докачкой
//
// Недописанная загрузка лежит в «локальный.part», размер сервера — в «локальный.part.meta».
// Повторный get продолжает с последнего полного блока. Если tsize на сервере изменился,
// .part удаляется и файл качается заново. Ctrl+C и --stop-after обрывают передачу и оставляют .part.

using System.Net;
using System.Net.Sockets;
using Tftp;

var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancel.Cancel();
    Console.WriteLine();
    Console.WriteLine("Остановка. Если это загрузка, прогресс останется в файле .part.");
};

if (!TryParse(args, out var job, out var error))
{
    Console.Error.WriteLine(error);
    PrintHelp();
    return 1;
}

try
{
    var address = Resolve(job.Host);
    var server = new IPEndPoint(address, job.Port);
    return job.Command switch
    {
        "прочитать" => ReadPlain(server, job, cancel.Token),
        "get" => Download(server, job, cancel.Token),
        "put" => Upload(server, job, cancel.Token),
        _ => 1
    };
}
catch (OperationCanceledException)
{
    return 2;
}
catch (Exception ex) when (ex is TftpException or SocketException or IOException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static int ReadPlain(IPEndPoint server, Job job, CancellationToken cancel)
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(job.Local));
    if (!string.IsNullOrEmpty(directory))
        Directory.CreateDirectory(directory);

    using var output = new FileStream(job.Local, FileMode.Create, FileAccess.Write, FileShare.None);
    var result = TftpClient.Get(server, job.Remote, output, new Dictionary<string, string>(), Settings(job, cancel));
    Console.WriteLine();
    Console.WriteLine(result.StoppedEarly
        ? "Чтение остановлено."
        : $"Файл записан: {job.Local}");
    return result.StoppedEarly ? 2 : 0;
}

static int Download(IPEndPoint server, Job job, CancellationToken cancel)
{
    var part = job.Local + ".part";
    var meta = part + ".meta";
    var directory = Path.GetDirectoryName(Path.GetFullPath(job.Local));
    if (!string.IsNullOrEmpty(directory))
        Directory.CreateDirectory(directory);

    for (var pass = 0; pass < 2; pass++)
    {
        long? saved = File.Exists(part) ? ReadTsize(meta) : null;
        if (!File.Exists(part) && File.Exists(meta))
            File.Delete(meta);

        var blkoff = 0;
        if (File.Exists(part))
        {
            var length = new FileInfo(part).Length;
            blkoff = (int)(length / Packets.BlockSize);
            using var trim = new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.None);
            trim.SetLength((long)blkoff * Packets.BlockSize);
        }

        if (blkoff > 0)
            Console.WriteLine($"Найден {Path.GetFileName(part)}: продолжаю с блока {blkoff + 1}.");

        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["tsize"] = "0",
            ["blkoff"] = blkoff.ToString()
        };

        using var output = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        output.Seek(0, SeekOrigin.End);
        try
        {
            var result = TftpClient.Get(server, job.Remote, output, options, Settings(job, cancel, accepted =>
            {
                if (!accepted.TryGetValue("tsize", out var sizeText) || !long.TryParse(sizeText, out var size))
                    throw new TftpException(0, "Сервер не сообщил tsize");
                if (saved is long previous && previous != size)
                    throw new SizeChangedException();

                var off = 0;
                if (accepted.TryGetValue("blkoff", out var offText))
                    off = int.Parse(offText);
                output.SetLength((long)off * Packets.BlockSize);
                output.Seek(0, SeekOrigin.End);
                File.WriteAllText(meta, $"tsize={size}\n");
            }));

            output.Dispose();
            if (result.StoppedEarly || cancel.IsCancellationRequested)
            {
                Console.WriteLine();
                Console.WriteLine($"Загрузка прервана. Повторите команду — она продолжится с {part}.");
                return 2;
            }

            File.Move(part, job.Local, overwrite: true);
            if (File.Exists(meta))
                File.Delete(meta);
            Console.WriteLine();
            Console.WriteLine($"Файл получен: {job.Local}");
            return 0;
        }
        catch (SizeChangedException)
        {
            output.Dispose();
            if (File.Exists(part))
                File.Delete(part);
            if (File.Exists(meta))
                File.Delete(meta);
            if (pass == 1)
                throw new TftpException(0, "Размер файла на сервере изменился повторно");
            Console.WriteLine("Размер файла на сервере изменился, начинаю загрузку заново.");
        }
    }

    return 1;
}

static int Upload(IPEndPoint server, Job job, CancellationToken cancel)
{
    if (!File.Exists(job.Local))
        throw new TftpException(1, "Локальный файл не найден");

    using var input = File.OpenRead(job.Local);
    var length = input.Length;
    var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["tsize"] = length.ToString()
    };

    var result = TftpClient.Put(server, job.Remote, input, options, Settings(job, cancel, accepted =>
    {
        if (!accepted.TryGetValue("tsize", out var sizeText) || !long.TryParse(sizeText, out var size) || size != length)
            throw new TftpException(0, "Сервер подтвердил другой размер файла");
        if (accepted.TryGetValue("blkoff", out var offText) && int.TryParse(offText, out var off) && off > 0)
            Console.WriteLine($"Сервер уже принял {off} блок(ов), продолжаю отправку.");
    }));

    Console.WriteLine();
    if (result.StoppedEarly || cancel.IsCancellationRequested)
    {
        Console.WriteLine("Отправка прервана. Повторите команду — сервер продолжит из своего .part.");
        return 2;
    }

    Console.WriteLine($"Файл отправлен: {job.Remote}");
    return 0;
}

static ClientSettings Settings(Job job, CancellationToken cancel, Action<IReadOnlyDictionary<string, string>>? onOack = null)
{
    return new ClientSettings
    {
        TimeoutMs = job.TimeoutMs,
        Retries = job.Retries,
        StopAfterBlocks = job.StopAfter,
        Cancellation = cancel,
        OnOack = onOack,
        Progress = job.Quiet ? null : (done, total) => ConsoleBar.Draw(job.Command, done, total)
    };
}

static long? ReadTsize(string path)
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

static IPAddress Resolve(string host)
{
    if (IPAddress.TryParse(host, out var address))
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            throw new TftpException(4, "Нужен адрес IPv4");
        return address;
    }

    var found = Dns.GetHostAddresses(host).FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork);
    if (found is null)
        throw new TftpException(4, $"Не удалось разрешить {host} в IPv4");
    return found;
}

static bool TryParse(string[] args, out Job job, out string error)
{
    job = new Job();
    error = "";
    var words = new List<string>();
    var port = 6969;
    var timeoutMs = 2000;
    var retries = 5;
    int? stopAfter = null;
    var quiet = false;

    try
    {
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port":
                    port = int.Parse(args[++i]);
                    break;
                case "--timeout":
                    timeoutMs = int.Parse(args[++i]);
                    break;
                case "--retries":
                    retries = int.Parse(args[++i]);
                    break;
                case "--stop-after":
                    stopAfter = int.Parse(args[++i]);
                    break;
                case "--quiet":
                    quiet = true;
                    break;
                case "--help":
                case "-h":
                    error = "";
                    return false;
                default:
                    words.Add(args[i]);
                    break;
            }
        }
    }
    catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException)
    {
        error = "Не разобраны аргументы командной строки.";
        return false;
    }

    if (words.Count != 4 || words[0] is not ("прочитать" or "get" or "put"))
    {
        error = "Нужна команда: прочитать, get или put.";
        return false;
    }

    var local = words[0] == "put" ? words[2] : words[3];
    var remote = words[0] == "put" ? words[3] : words[2];
    job = new Job(words[0], words[1], remote, local, port, timeoutMs, retries, stopAfter, quiet);
    return true;
}

static void PrintHelp()
{
    Console.WriteLine("""
        клиент_докачки прочитать <хост> <удалённый файл> <локальный файл> [опции]
        клиент_докачки get       <хост> <удалённый файл> <локальный файл> [опции]
        клиент_докачки put       <хост> <локальный файл> <удалённый файл> [опции]

        Опции: --port 6969  --timeout 2000  --retries 5  --stop-after N  --quiet
        """);
}

sealed class SizeChangedException : Exception;

readonly record struct Job(
    string Command = "",
    string Host = "",
    string Remote = "",
    string Local = "",
    int Port = 6969,
    int TimeoutMs = 2000,
    int Retries = 5,
    int? StopAfter = null,
    bool Quiet = false);
