// Runs talk.pyw inside this process, so Windows sees one real app with its own name, icon and taskbar button.
// Also shows the icon next to the clock, and makes sure only one copy runs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
static class Program {
    const string Python = @"PYTHON_FOLDER"; // filled in by install.ps1
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool SetDllDirectory(string path);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int process);
    [DllImport("shcore")] static extern int SetProcessDpiAwareness(int level);
    [DllImport("PYTHON_DLL", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)] static extern int Py_Main(int count, string[] args);
    [STAThread] static int Main(string[] options) {
        bool first;
        var open = new EventWaitHandle(false, EventResetMode.AutoReset, "DeskMurmur", out first); // talk.pyw waits for both
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "DeskMurmurQuit");
        AllowSetForegroundWindow(-1);
        if (!first) { open.Set(); return 0; } // already running: bring that one up instead
        SetProcessDpiAwareness(1);
        string exe = Application.ExecutablePath;
        var tray = new NotifyIcon { Text = "DeskMurmur", Icon = Icon.ExtractAssociatedIcon(exe) };
        var ui = new Thread(() => {
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) open.Set(); };
            tray.ContextMenu = new ContextMenu(new[] {
                new MenuItem("Open", (s, e) => open.Set()), new MenuItem("Quit", (s, e) => quit.Set()) });
            tray.Visible = true;
            Application.Run();
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.IsBackground = true;
        ui.Start();
        SetDllDirectory(Python);
        Environment.SetEnvironmentVariable("PYTHONHOME", Python);
        try {
            var args = new List<string> { exe, Path.Combine(Path.GetDirectoryName(exe), "talk.pyw") };
            args.AddRange(options);
            return Py_Main(args.Count, args.ToArray());
        }
        catch (DllNotFoundException) { return NoPython("is missing or was moved"); }
        catch (BadImageFormatException) { return NoPython("is the one for ARM, and this needs the one for Intel and AMD (x64)"); }
        finally { tray.Visible = false; }
    }
    static int NoPython(string why) {
        const string page = "https://github.com/choclateoreo/deskmurmur#what-you-need";
        if (MessageBox.Show("DeskMurmur can't start, because Python " + why + ".\n\nGet it here, then open Install.cmd again:\n" + page + "\n\nOpen that page now?",
                "DeskMurmur", MessageBoxButtons.YesNo, MessageBoxIcon.Error) == DialogResult.Yes) System.Diagnostics.Process.Start(page);
        return 1;
    }
}
