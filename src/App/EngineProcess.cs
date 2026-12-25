using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace GrammarFixer;

/// Runs the offline grammar engine as a hidden helper that ends together with this program.
sealed class EngineProcess : IDisposable
{
    readonly nint _job;
    readonly object _lock = new();
    Process? _process;
    int _port, _starts;
    bool _disposed;

    /// Address of the engine, or null when it is not running.
    public string? Url { get { lock (_lock) return _process is { HasExited: false } ? $"http://127.0.0.1:{_port}" : null; } }
    public bool FilesMissing { get; private set; }

    public EngineProcess()
    {
        _job = Native.CreateJobObjectW(0, null);
        const int size = 144, killOnClose = 0x2000;     // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, 64-bit
        nint info = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i += 4) Marshal.WriteInt32(info, i, 0);
        Marshal.WriteInt32(info, 16, killOnClose);
        Native.SetInformationJobObject(_job, 9, info, size);
        Marshal.FreeHGlobal(info);
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed || _starts >= 5) return;
            _starts++;
            string home = AppContext.BaseDirectory, java = Path.Combine(home, "engine", "java", "bin", "javaw.exe"), libs = Path.Combine(home, "engine", "libs");
            if (!File.Exists(java) || !Directory.Exists(libs)) { FilesMissing = true; return; }
            _port = FreePort();
            var start = new ProcessStartInfo(java) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = libs };
            foreach (string a in new[] { "-Xmx512m", "-XX:+UseSerialGC", "-XX:-CreateCoredumpOnCrash", "-XX:ErrorFile=NUL", "-cp", "*", "org.languagetool.server.HTTPServer", "--port", _port.ToString() })
                start.ArgumentList.Add(a);
            foreach (string v in new[] { "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "CLASSPATH" }) start.Environment.Remove(v);
            var process = Process.Start(start)!;
            Native.AssignProcessToJobObject(_job, process.Handle);
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Task.Delay(3000).ContinueWith(_ => Start());
            _process = process;
        }
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; } finally { l.Stop(); }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            try { _process?.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            Native.CloseHandle(_job);
        }
    }
}
