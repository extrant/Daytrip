using System.Text;

namespace Daytrip;

/// <summary>每一步执行前先写进磁盘，游戏崩了也能看出停在哪。不记录角色名和账号信息。第一次写时才建文件，正常登录不留日志。</summary>
internal sealed class StepLog(string directory) : IDisposable
{
    private FileStream? _file;

    public string? Error { get; private set; }

    public void Write(string text)
    {
        if (Error is not null) return;
        try
        {
            _file ??= Create();
            _file.Write(Encoding.UTF8.GetBytes($"{DateTime.Now:HH:mm:ss.fff} {text}\n"));
            _file.Flush(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error = ex.Message; }
    }

    private FileStream Create()
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, $"offline_{DateTime.Now:yyyyMMdd_HHmmss}.log"), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1, FileOptions.WriteThrough);
    }

    public void Dispose() => _file?.Dispose();
}
