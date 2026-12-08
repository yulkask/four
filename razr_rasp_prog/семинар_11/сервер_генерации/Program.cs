// Задание 1б. TFTP-сервер ничего не читает с диска: тело ответа считается по ходу передачи.
// В памяти лежит только текущий блок на 512 байт (его держит общий движок TFTP).
// Повтор блока не требует хранить всю последовательность: байт с номером n
// считается заново по формуле, поэтому при тех же параметрах ответ всегда одинаковый.
//
// Имена в RRQ:
//   random:количество:минимум:максимум:seed  — count чисел int32, little-endian, каждое в [min, max]
//   pattern:размер:байт                      — один и тот же байт, повторённый size раз
//   sequence:размер:старт                    — байты start, start+1, ... с переполнением через 255

using System.Net.Sockets;
using Tftp;

var port = 6969;
var timeoutMs = 2000;
var retries = 5;

if (!TryReadArgs(args, ref port, ref timeoutMs, ref retries))
    return 1;

Console.WriteLine("Шаблоны: random:count:min:max:seed | pattern:size:byte | sequence:size:start");

try
{
    ServerHost.Listen(port, OpenGenerated, timeoutMs, retries);
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Не удалось занять порт {port}: {ex.Message}");
    return 1;
}

return 0;

static Session OpenGenerated(IncomingRequest request)
{
    if (request.IsWrite)
        throw new TftpException(2, "Сервер генерации принимает только чтение (RRQ)");

    var parts = request.Name.Split(':');
    var kind = parts[0].ToLowerInvariant();
    Generated source = kind switch
    {
        "random" when parts.Length == 5 => RandomSource.Parse(parts),
        "pattern" when parts.Length == 3 => PatternSource.Parse(parts),
        "sequence" when parts.Length == 3 => SequenceSource.Parse(parts),
        _ => throw new TftpException(4, "Ожидалось random:count:min:max:seed, pattern:size:byte или sequence:size:start")
    };

    Console.WriteLine($"RRQ {request.Name} от {request.Remote.Address}:{request.Remote.Port}, {source.Length} байт");
    return new GeneratedSession(source);
}

static bool TryReadArgs(string[] args, ref int port, ref int timeoutMs, ref int retries)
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
            case "--help":
            case "-h":
                Console.WriteLine("сервер_генерации [--port 6969] [--timeout 2000] [--retries 5]");
                return false;
            default:
                Console.Error.WriteLine($"Неизвестный аргумент: {args[i]}");
                return false;
        }
    }

    return true;
}

abstract class Generated
{
    public abstract long Length { get; }
    public abstract int ReadAt(long offset, byte[] destination, int count);
}

sealed class GeneratedSession : Session
{
    readonly Generated _source;

    public GeneratedSession(Generated source) => _source = source;

    public override bool IsWrite => false;
    public override long Total => _source.Length;

    public override int Read(int logicalBlock, byte[] destination)
    {
        var offset = (long)(logicalBlock - 1) * Packets.BlockSize;
        if (offset >= _source.Length)
            return 0;
        var count = (int)Math.Min(Packets.BlockSize, _source.Length - offset);
        return _source.ReadAt(offset, destination, count);
    }
}

sealed class PatternSource : Generated
{
    readonly long _size;
    readonly byte _value;

    PatternSource(long size, byte value)
    {
        _size = size;
        _value = value;
    }

    public override long Length => _size;

    public static PatternSource Parse(string[] parts)
    {
        if (!long.TryParse(parts[1], out var size) || size < 0)
            throw new TftpException(4, "pattern: размер должен быть неотрицательным числом");
        if (!int.TryParse(parts[2], out var value) || value is < 0 or > 255)
            throw new TftpException(4, "pattern: байт должен быть от 0 до 255");
        return new PatternSource(size, (byte)value);
    }

    public override int ReadAt(long offset, byte[] destination, int count)
    {
        destination.AsSpan(0, count).Fill(_value);
        return count;
    }
}

sealed class SequenceSource : Generated
{
    readonly long _size;
    readonly int _start;

    SequenceSource(long size, int start)
    {
        _size = size;
        _start = start;
    }

    public override long Length => _size;

    public static SequenceSource Parse(string[] parts)
    {
        if (!long.TryParse(parts[1], out var size) || size < 0)
            throw new TftpException(4, "sequence: размер должен быть неотрицательным числом");
        if (!int.TryParse(parts[2], out var start) || start is < 0 or > 255)
            throw new TftpException(4, "sequence: старт должен быть от 0 до 255");
        return new SequenceSource(size, start);
    }

    public override int ReadAt(long offset, byte[] destination, int count)
    {
        for (var i = 0; i < count; i++)
            destination[i] = (byte)(_start + offset + i);
        return count;
    }
}

sealed class RandomSource : Generated
{
    // LCG из Numerical Recipes. Модуль 2^32 получается сам: умножение uint в C# его отбрасывает.
    const uint Multiplier = 1664525;
    const uint Increment = 1013904223;

    readonly long _count;
    readonly int _min;
    readonly int _max;
    readonly uint _seed;
    readonly long _span;

    RandomSource(long count, int min, int max, uint seed)
    {
        _count = count;
        _min = min;
        _max = max;
        _seed = seed;
        _span = (long)max - min + 1;
    }

    public override long Length => _count * 4;

    public static RandomSource Parse(string[] parts)
    {
        if (!long.TryParse(parts[1], out var count) || count < 0)
            throw new TftpException(4, "random: количество должно быть неотрицательным");
        if (!int.TryParse(parts[2], out var min) || !int.TryParse(parts[3], out var max) || min > max)
            throw new TftpException(4, "random: нужны целые границы min <= max");
        uint seed;
        if (!uint.TryParse(parts[4], out seed))
        {
            if (!int.TryParse(parts[4], out var signed))
                throw new TftpException(4, "random: seed должен быть целым числом");
            seed = unchecked((uint)signed);
        }

        return new RandomSource(count, min, max, seed);
    }

    public override int ReadAt(long offset, byte[] destination, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var index = offset + i;
            var value = Number(index / 4);
            var shift = (int)(index % 4) * 8;
            destination[i] = (byte)(unchecked((uint)value) >> shift);
        }

        return count;
    }

    int Number(long index)
    {
        var state = Jump(_seed, index + 1);
        if (_span == 1L << 32)
            return unchecked((int)state);
        return (int)(_min + (long)(state % (uint)_span));
    }

    // state после steps шагов, не проходя их по одному: одинаковый seed всегда даёт тот же байт.
    static uint Jump(uint state, long steps)
    {
        uint mul = 1;
        uint add = 0;
        uint stepMul = Multiplier;
        uint stepAdd = Increment;
        while (steps > 0)
        {
            if ((steps & 1) == 1)
            {
                add = unchecked(add * stepMul + stepAdd);
                mul = unchecked(mul * stepMul);
            }

            stepAdd = unchecked(stepAdd * stepMul + stepAdd);
            stepMul = unchecked(stepMul * stepMul);
            steps >>= 1;
        }

        return unchecked(mul * state + add);
    }
}
