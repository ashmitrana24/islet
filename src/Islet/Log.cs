using System.IO;

namespace Islet;

/// <summary>A small capped log in %LOCALAPPDATA%\Islet. Never throws and never leaves the machine.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Seen = [];

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Islet");
    private static string FilePath => Path.Combine(Folder, "log.txt");

    public static void Error(string where, Exception e) => Write($"{where}: {e}", $"{where}:{e.GetType().Name}");

    public static void Info(string message) => Write(message, message);

    private static void Write(string text, string key)
    {
        lock (Gate)
        {
            // The same failure repeating every second should not fill the disk.
            Seen[key] = Seen.GetValueOrDefault(key) + 1;
            if (Seen[key] > 5) return;
            try
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > 512 * 1024) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }
}
