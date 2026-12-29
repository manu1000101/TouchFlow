using TouchFlow.Core;

namespace TouchFlow.Logging;

/// <summary>
/// Small local log for diagnosing faults. Callers log device facts, action names and errors only;
/// never window titles, media titles, keys or finger positions.
/// </summary>
public sealed class FileLog : ILog
{
    private const long MaxBytes = 1_000_000;
    private readonly Lock _gate = new();
    private readonly string _path;

    public string Folder { get; }

    public FileLog(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "touchflow.log");
    }

    public void Info(string message) => Write("INFO ", message);
    public void Warn(string message) => Write("WARN ", message);
    public void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private void Write(string level, string message)
    {
        try
        {
            lock (_gate)
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes) File.Move(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { /* logging must never break the app */ }
        catch (UnauthorizedAccessException) { }
    }
}
