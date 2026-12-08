namespace Tftp;

/// <summary>
/// Ошибка, которую по протоколу TFTP надо отдать второй стороне пакетом ERROR.
/// Code — номер из RFC 1350: 1 файл не найден, 2 доступ запрещён, 3 диск переполнен,
/// 4 неверная операция, 5 чужой TID.
/// </summary>
public sealed class TftpException : Exception
{
    public ushort Code { get; }

    public TftpException(ushort code, string message) : base(message)
    {
        Code = code;
    }
}

/// <summary>
/// Вторая сторона прислала ERROR или просто перестала отвечать так, что свой ERROR слать уже не нужно.
/// </summary>
public sealed class PeerStoppedException : Exception
{
    public PeerStoppedException(string message) : base(message)
    {
    }
}
