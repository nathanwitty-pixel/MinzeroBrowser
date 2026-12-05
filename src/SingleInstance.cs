using System.IO;
using System.IO.Pipes;

namespace Minzero;

/// One window. A second launch (a link clicked in another app) hands its
/// addresses to the one already running and leaves.
public static class SingleInstance
{
    // One per user and data folder, so a test copy (MINZERO_HOME) runs beside the real one.
    static readonly string Id = "MinzeroBrowser-" + Environment.UserName + "-" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Paths.Data.ToLowerInvariant())))[..10];
    static Mutex? _mutex;

    public static bool First()
    {
        _mutex = new Mutex(true, Id, out var created);
        return created;
    }

    public static bool Send(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Id, PipeDirection.Out);
            pipe.Connect(3000);
            using var w = new StreamWriter(pipe);
            w.WriteLine(args.Length == 0 ? "" : string.Join("\u001f", args));
            w.Flush();
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string[]> received)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(Id, PipeDirection.In, 1);
                    pipe.WaitForConnection();
                    using var r = new StreamReader(pipe);
                    var line = r.ReadLine() ?? "";
                    var args = line.Length == 0 ? Array.Empty<string>() : line.Split('\u001f');
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => received(args));
                }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true };
        t.Start();
    }
}
