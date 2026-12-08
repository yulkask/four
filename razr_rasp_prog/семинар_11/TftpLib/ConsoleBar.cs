namespace Tftp;

public static class ConsoleBar
{
    const int Width = 30;
    static readonly object Gate = new();

    public static void Draw(string title, long done, long total)
    {
        var ratio = total > 0 ? Math.Clamp((double)done / total, 0, 1) : 0;
        var filled = total > 0 ? (int)Math.Round(ratio * Width) : 0;
        filled = Math.Clamp(filled, 0, Width);
        var bar = new string('=', filled) + new string(' ', Width - filled);
        var percent = total > 0 ? $"{ratio * 100,5:0.0}%" : "     ";
        var goal = total > 0 ? total : done;
        var line = $"{title} [{bar}] {percent} {done}/{goal} байт";
        if (line.Length < 88)
            line = line.PadRight(88);
        else if (line.Length > 88)
            line = line[..88];

        lock (Gate)
            Console.Write("\r" + line);
    }
}
