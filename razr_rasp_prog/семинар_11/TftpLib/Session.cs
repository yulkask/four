namespace Tftp;

/// <summary>
/// Одна передача файла. Сервер создаёт сессию на каждый RRQ/WRQ,
/// движок только гоняет блоки по 512 байт и повторяет их при потере.
/// </summary>
public abstract class Session : IDisposable
{
    /// <summary>Опции, которые сервер согласен подтвердить пакетом OACK. Пусто — работаем как классический TFTP.</summary>
    public virtual IReadOnlyDictionary<string, string> Options { get; } =
        new Dictionary<string, string>();

    public abstract bool IsWrite { get; }

    /// <summary>Номер первого блока данных. 1 — с начала файла, blkoff+1 — продолжение докачки.</summary>
    public virtual int FirstBlock => 1;

    /// <summary>Полный размер передачи в байтах. -1, если он заранее неизвестен.</summary>
    public virtual long Total => -1;

    public Action<long, long>? Progress { get; set; }

    /// <summary>Скопировать тело блока в буфер (буфер длиной 512). Меньше 512 — это последний блок.</summary>
    public virtual int Read(int logicalBlock, byte[] destination) => 0;

    public virtual void Write(int logicalBlock, ReadOnlySpan<byte> data)
    {
    }

    public virtual void Complete()
    {
    }

    public virtual void Fail()
    {
    }

    public virtual void Dispose()
    {
    }
}

public sealed record IncomingRequest(
    bool IsWrite,
    string Name,
    string Mode,
    Dictionary<string, string> Options,
    System.Net.IPEndPoint Remote);
