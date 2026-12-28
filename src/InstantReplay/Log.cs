namespace InstantReplay;

/// <summary>A small text log, rotated once so it can never fill the disk.</summary>
static class Log
{
    const long MaxBytes = 1024 * 1024;
    static readonly Lock gate = new();

    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InstantReplay", "log.txt");

    public static void Info(string message) => Write(message);

    public static void Error(string message, Exception? e = null) => Write(e == null ? $"ERROR {message}" : $"ERROR {message}: {e}");

    static void Write(string line)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
