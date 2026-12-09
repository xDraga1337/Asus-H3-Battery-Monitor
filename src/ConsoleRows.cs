namespace AsusH3BatteryProbe;

internal sealed class ConsoleRows
{
    private (int Left, int Top, int Width, int Height) viewport;
    private string[] previous = [];
    private int usedRows;
    private bool initialized;

    private static (int Left, int Top, int Width, int Height) Viewport =>
        (Console.WindowLeft, Console.WindowTop, Console.WindowWidth, Console.WindowHeight);

    internal bool SizeChanged => viewport != Viewport;

    internal bool Draw(string frame)
    {
        if (!initialized)
        {
            Console.Clear();
            initialized = true;
        }

        var next = Viewport;
        int width = next.Width - 1;
        int height = next.Height - 1;
        if (width <= 0 || height <= 0) return true;

        var rows = new List<string>();
        using var reader = new StringReader(frame);
        while (rows.Count < height && reader.ReadLine() is string line)
        {
            // Console control characters could move the cursor outside this row.
            line = string.Concat(line.Select(c => char.IsControl(c) ? ' ' : c));
            rows.Add(line.Length > width ? line[..(width - 1)] + "…" : line);
        }
        if (reader.Peek() >= 0)
            rows[^1] = "…";

        bool resized = viewport != next;
        usedRows = Math.Max(usedRows, rows.Count);
        try
        {
            bool wroteRow = false;
            WriteChanges(previous, rows, Math.Min(usedRows, height), width, resized,
                (row, value) =>
                {
                    Console.SetCursorPosition(next.Left, next.Top + row);
                    Console.Write(value);
                    wroteRow = true;
                });
            if (wroteRow) Console.SetCursorPosition(next.Left, next.Top + rows.Count);
        }
        catch (Exception ex) when (ex is IOException or ArgumentOutOfRangeException)
        {
            // A resize can invalidate coordinates between measuring and writing.
            if (next == Viewport) throw;
            viewport = default;
            return false;
        }
        previous = rows.ToArray();
        viewport = next;
        return true;
    }

    internal static void WriteChanges(IReadOnlyList<string> previous, IReadOnlyList<string> rows,
        int height, int width, bool repaint, Action<int, string> write)
    {
        for (int row = 0; row < height; row++)
        {
            string before = row < previous.Count ? previous[row] : "";
            string after = row < rows.Count ? rows[row] : "";
            if (repaint || before != after) write(row, after.PadRight(repaint ? width : before.Length));
        }
    }
}
