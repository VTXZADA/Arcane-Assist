using System.Text;
using ArcaneAssist.Core.Services;

namespace ArcaneAssist.SystemIntegration;

public sealed class FileAppLogger : IAppLogger
{
    private readonly object _gate = new();
    private readonly string _directory;

    public FileAppLogger(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(_directory);
    }

    public string LogDirectory => _directory;

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);
    public void Debug(string message) => Write("DEBUG", message, null);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                var file = Path.Combine(_directory, $"arcaneassist-{DateTime.Now:yyyyMMdd}.log");
                RotateIfNeeded(file);

                var builder = new StringBuilder();
                builder.Append('[').Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("] [")
                    .Append(level).Append("] ").AppendLine(message);
                if (exception is not null)
                {
                    builder.AppendLine(exception.ToString());
                    if (exception.InnerException is not null)
                        builder.AppendLine("--- inner ---").AppendLine(exception.InnerException.ToString());
                }

                File.AppendAllText(file, builder.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }

    private static void RotateIfNeeded(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length < 10 * 1024 * 1024) return;
        var archive = file + ".1";
        if (File.Exists(archive)) File.Delete(archive);
        File.Move(file, archive);
    }
}
