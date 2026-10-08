using System;
using System.Windows;
using System.Windows.Threading;

namespace MinimalPdf;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        // A bug in a render or layout path should never take the whole viewer down.
        app.DispatcherUnhandledException += (_, e) => { e.Handled = true; };
        string? file = args.Length > 0 ? args[0] : null;
        // File Explorer starts the program in the folder of the file it opens, and Windows keeps a handle on
        // a process's current folder for as long as it runs: that folder could not be renamed, nor a USB
        // stick ejected, while the window is open. Resolve the path first, then let go of the folder.
        try { if (!string.IsNullOrWhiteSpace(file)) file = System.IO.Path.GetFullPath(file); }
        catch (Exception) { /* the path is reported as unreadable when it is opened */ }
        try { Environment.CurrentDirectory = AppContext.BaseDirectory; }
        catch (Exception) { }
        return app.Run(new ViewerWindow(file));
    }
}
