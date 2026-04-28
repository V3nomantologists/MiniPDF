using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows;
using Application = System.Windows.Application;
using StartupEventArgs = System.Windows.StartupEventArgs;

namespace MiniPDF;

public partial class App : Application
{
    private const string MutexName = "MiniPDF_SingleInstance";
    private const string PipeName  = "MiniPDF_IPC";

    private Mutex? _mutex;

    private void OnStartup(object sender, StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out bool isFirst);

        if (!isFirst)
        {
            // Send the file path (or empty) to the running instance, then quit.
            SendToRunningInstance(e.Args.Length > 0 ? e.Args[0] : "");
            _mutex.Dispose();
            Shutdown(0);
            return;
        }

        // We are the first instance — start the pipe listener before showing the window.
        var main = new MainWindow();
        if (e.Args.Length > 0 && File.Exists(e.Args[0]))
            main.QueuedOpenPath = e.Args[0];
        main.Show();

        StartPipeServer(main);
    }

    private static void SendToRunningInstance(string path)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var sw = new StreamWriter(client);
            sw.WriteLine(path);
        }
        catch { }
    }

    private static void StartPipeServer(MainWindow main)
    {
        Thread t = new(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    server.WaitForConnection();
                    using var sr = new StreamReader(server);
                    var path = sr.ReadLine() ?? "";
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        main.Dispatcher.Invoke(() =>
                        {
                            main.Open(path);
                            main.Activate();
                            if (main.WindowState == WindowState.Minimized)
                                main.WindowState = WindowState.Normal;
                        });
                    }
                    else
                    {
                        main.Dispatcher.Invoke(() => { main.Activate(); });
                    }
                }
                catch { }
            }
        }) { IsBackground = true, Name = "IPCServer" };
        t.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
