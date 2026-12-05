using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DeskNotes;

public partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "DeskNotes";
    private const string MutexName = "DeskNotes-single-instance";
    private const string ShowEventName = "DeskNotes-show";

    public static new App Current => (App)Application.Current;

    private readonly List<NoteWindow> _open = new();
    private Mutex? _single;
    private EventWaitHandle? _show;
    private Forms.NotifyIcon? _tray;
    private Hotkeys? _hotkeys;
    private FileSystemWatcher? _watcher;
    private bool _hidden;

    protected override void OnStartup(StartupEventArgs e)
    {
        // The event exists before the mutex, so a second launch can signal as soon as it sees we are running.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _single = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            _show.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // A crash with no window is invisible; leave a trail next to the notes.
        DispatcherUnhandledException += (_, args) =>
        {
            NoteStore.Log(args.Exception.ToString());
            // The app is about to close; keep what was typed in the last moment before it goes.
            foreach (var w in _open) w.FlushSave();
        };

        var notes = NoteStore.LoadAll();
        if (notes.Count == 0)
            notes.Add(new Note { Text = "Right-click for layer, colour and size.\nDrag by the edge. Ctrl+wheel resizes text." });

        foreach (var n in notes) Open(n);
        WatchNotesFolder();
        _hotkeys = new Hotkeys(() => NewNote(atCursor: true), ToggleAll);
        BuildTray();
        // After the notes exist, so a signal that arrived during startup still shows them.
        new Thread(WatchShow) { IsBackground = true, Name = "DeskNotes.Show" }.Start();
    }

    // Windows can end the process soon after this returns, before OnExit gets a turn.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        foreach (var w in _open) w.FlushSave();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var w in _open) w.FlushSave();
        _watcher?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }

    // A second launch sets the event. The thread is background, so quitting does not wait on it.
    private void WatchShow()
    {
        while (_show is not null && _show.WaitOne())
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(ShowAll);
        }
    }

    // Notes are plain files that Obsidian or Notepad can edit while DeskNotes runs. Show those edits
    // on the note straight away, so the next thing typed there builds on them instead of an old copy.
    // Missed events (a full buffer) are fine: every save checks the file before writing.
    private void WatchNotesFolder()
    {
        _watcher = new FileSystemWatcher(NoteStore.NotesDir, "*.md")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        _watcher.Changed += (_, e) => NoteFileChanged(e.FullPath);
        _watcher.Created += (_, e) => NoteFileChanged(e.FullPath);
        _watcher.Renamed += (_, e) => NoteFileChanged(e.FullPath);
        _watcher.EnableRaisingEvents = true;
    }

    // Runs on a thread-pool thread; the windows belong to the UI thread.
    private void NoteFileChanged(string path)
    {
        var id = Path.GetFileNameWithoutExtension(path);
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var w in _open)
                if (w.Note.Id == id) w.QueueReload();
        });
    }

    private void ShowAll()
    {
        if (Dispatcher.HasShutdownStarted) return;
        _hidden = false;
        foreach (var w in _open) w.Visibility = Visibility.Visible;
    }

    private void Open(Note n)
    {
        var w = new NoteWindow(n);
        _open.Add(w);
        w.Show();
    }

    public void NewNote(NoteWindow? near = null, bool atCursor = false)
    {
        var n = new Note();
        if (atCursor && Native.GetCursorPos(out var p))
        {
            // Cursor is in physical pixels; WPF wants device-independent ones.
            var scale = Native.GetDpiForSystem() / 96.0;
            n.X = p.x / scale;
            n.Y = p.y / scale;
        }
        if (near is not null)
        {
            n.X = near.Left + 30;
            n.Y = near.Top + 30;
            n.W = near.Width;
            n.H = near.Height;
            n.Color = near.Note.Color;
            n.FontSize = near.Note.FontSize;
            n.Opacity = near.Note.Opacity;
            n.Z = near.Note.Z;
        }
        NoteStore.Save(n);
        Open(n);
    }

    public void Delete(NoteWindow w)
    {
        w.FlushSave(); // so the copy in the trash has the last few keystrokes too
        try
        {
            NoteStore.Trash(w.Note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Could not move the note to the trash folder.\n\n{ex.Message}", "DeskNotes");
            return;
        }
        w.CancelSave(); // a retry still waiting would write the note straight back
        _open.Remove(w);
        w.Close();
    }

    // A stored flag goes stale when the only note on screen is deleted.
    private void ToggleAll()
    {
        _hidden = _open.Any(w => w.Visibility == Visibility.Visible);
        foreach (var w in _open) w.Visibility = _hidden ? Visibility.Hidden : Visibility.Visible;
    }

    private static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string registered && RegisteredExe(registered);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value && Environment.ProcessPath is { } exe) key.SetValue(RunName, "\"" + exe + "\"");
            else key.DeleteValue(RunName, throwOnMissingValue: false);
        }
    }

    // The tick stays off when the stored path is an old copy of the exe.
    private static bool RegisteredExe(string registered)
    {
        if (Environment.ProcessPath is not { } exe) return false;
        return string.Equals(registered.Trim().Trim('"'), exe, StringComparison.OrdinalIgnoreCase);
    }

    private void BuildTray()
    {
        var menu = new Forms.ContextMenuStrip();
        var fresh = new Forms.ToolStripMenuItem("New note", null, (_, _) => NewNote());
        if (_hotkeys?.NewNoteRegistered == true) fresh.ShortcutKeyDisplayString = "Ctrl+Alt+N";
        menu.Items.Add(fresh);
        var toggle = new Forms.ToolStripMenuItem("Show / hide all", null, (_, _) => ToggleAll());
        if (_hotkeys?.ToggleRegistered == true) toggle.ShortcutKeyDisplayString = "Ctrl+Alt+H";
        menu.Items.Add(toggle);
        menu.Items.Add(new Forms.ToolStripSeparator());

        var startup = new Forms.ToolStripMenuItem("Start with Windows") { CheckOnClick = true, Checked = StartsWithWindows };
        startup.CheckedChanged += (_, _) => StartsWithWindows = startup.Checked;
        menu.Items.Add(startup);

        menu.Items.Add("Open notes folder", null, (_, _) =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = NoteStore.NotesDir,
                UseShellExecute = true,
            }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIcon(),
            Text = "DeskNotes",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => NewNote();
    }

    // The same icon the exe carries. Asking for the small icon size makes Windows pick the frame
    // drawn for the tray (16, 20 or 24 px by display scale) instead of shrinking a big one.
    private static Drawing.Icon TrayIcon()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/DeskNotes.ico")).Stream;
        return new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
}
