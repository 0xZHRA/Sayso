// Sayso: press Ctrl+Space, talk, press Ctrl+Space again. Esc cancels.
// Ctrl+Alt+V puts the last text in once more.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Sayso")]
[assembly: AssemblyVersion("1.0.0.0")]

public sealed class App : Form
{
    const int RestAfterMs = 60 * 1000;          // give memory back when not in use
    const int SilenceMs = 30 * 1000;            // stop listening after this long without words
    const int DeafMs = 5 * 1000;                // nothing at all from the microphone: say so
    const int UndoMs = 5 * 1000;                // how long a cancelled dictation can come back
    const string HowToInsert = "Ctrl+Space to insert";
    const string AdminApp = "Can't type into an admin app. Click another, then Ctrl+Space";

    public static Func<IMic> OpenMic = delegate { return new Mic(); };

    static readonly int OpenPanel = RegisterWindowMessage("Sayso.OpenPanel");

    readonly Wave wave = new Wave();
    readonly Panel panel = new Panel();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer rest = new System.Windows.Forms.Timer { Interval = RestAfterMs };
    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 500 };
    readonly System.Windows.Forms.Timer close = new System.Windows.Forms.Timer();   // ends messages
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly object loading = new object();
    Asr asr;
    Dictation latest;                           // null when nothing runs
    string waiting;                             // finished words that are not inserted yet
    string cancelled;                           // words that Ctrl+Space can still bring back
    volatile string last;                       // the last text that went in, only ever in memory
    bool inserting;                             // waiting words are on their way

    enum Then { Insert, Keep, Drop }

    sealed class Dictation
    {
        public readonly Session Session = new Session();
        public readonly IMic Mic = OpenMic();
        public readonly ManualResetEvent Cut = new ManualResetEvent(false);
        public Thread Thread;
        public bool Ending;
        public volatile Then Then = Then.Insert;
        public volatile string Heard = "";      // the words so far
        public string Left = "";                // words that could not be inserted
        public string Hint = HowToInsert;       // shown under them
        public long LastWord, LastAudio;
        public float Loudest;
    }

    [STAThread]
    public static void Main()
    {
        bool first;
        using (new Mutex(true, "Sayso.CtrlSpace", out first))
        {
            if (!first)
            {
                // Already running, for example started again from the Start menu.
                AllowSetForegroundWindow(-1);
                PostMessage(new IntPtr(0xFFFF), OpenPanel, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Application.EnableVisualStyles();
            var app = new App();
            if (app.Handle != IntPtr.Zero && app.Ready()) Application.Run();
            app.tray.Visible = false;
        }
    }

    bool Ready()
    {
        if (!RegisterHotKey(Handle, 1, 0x4000 | 2, 0x20))   // Ctrl+Space, no auto-repeat
        {
            MessageBox.Show("Ctrl+Space is already used by another app. Close that app and start Sayso again.", "Sayso");
            return false;
        }
        RegisterHotKey(Handle, 3, 0x4000 | 3, 0x56);        // Ctrl+Alt+V. If another app has it, Sayso does without
        using (var ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("sayso.ico")) tray.Icon = new Icon(ico, SystemInformation.SmallIconSize);
        tray.Text = "Sayso: press Ctrl+Space and talk";
        tray.ContextMenu = new ContextMenu(new[] { new MenuItem("Quit", delegate { Application.Exit(); }) });
        tray.MouseUp += delegate(object o, MouseEventArgs e)
        {
            // Not while talking, and not if this same click has just closed it.
            if (e.Button == MouseButtons.Left && latest == null && (DateTime.UtcNow - panel.ClosedAt).TotalMilliseconds > 300) panel.Open();
        };
        tray.Visible = true;
        rest.Tick += delegate { rest.Stop(); Rest(); };
        watch.Tick += delegate { Watch(); };
        close.Tick += delegate { cancelled = null; Shut(); };
        ThreadPool.QueueUserWorkItem(delegate { try { Model(); } catch (Exception) { } Post(Rest); });
        return true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312)
        {
            if ((int)m.WParam == 1) Toggle();
            else if ((int)m.WParam == 3) Again();
            else Cancel();
        }
        else if (m.Msg == OpenPanel && latest == null && !panel.Visible) panel.Open();
        base.WndProc(ref m);
    }

    // Esc belongs to Sayso only while the island is open.
    void Esc(bool on)
    {
        if (on) RegisterHotKey(Handle, 2, 0x4000, 0x1B);
        else UnregisterHotKey(Handle, 2);
    }

    void Toggle()
    {
        if (inserting) return;
        if (latest != null && !latest.Ending) End(latest, Then.Insert);
        else if (latest != null && latest.Then == Then.Drop)
        {
            latest.Then = Then.Keep;            // cancelled a moment ago: bring it back
            close.Stop();
            wave.Stay(latest.Heard, HowToInsert);
        }
        else if (latest != null) Begin();       // still inserting the last one: go straight on
        else if (cancelled != null)
        {
            close.Stop();
            Keep(cancelled, HowToInsert);
            cancelled = null;
        }
        else if (waiting != null) InsertWaiting();
        else Begin();
    }

    // Puts the last text in again, for when it went to the wrong place. Words that
    // still wait in the island are the last ones, so those go in first.
    void Again()
    {
        if (latest != null || inserting || cancelled != null) return;
        if (waiting == null) waiting = last;
        if (waiting != null) InsertWaiting();
    }

    void Cancel()
    {
        if (latest != null && latest.Then != Then.Drop)
        {
            bool words = latest.Heard.Length > 0;
            if (latest.Ending) latest.Then = Then.Drop;
            else End(latest, Then.Drop);
            if (words) AskBack();
            else Shut();
        }
        else if (latest == null && waiting != null)
        {
            cancelled = waiting;
            waiting = null;
            AskBack();
        }
        else { cancelled = null; Shut(); } // Esc twice: really gone
    }

    void AskBack() { Say("Cancelled", "Ctrl+Space brings it back", UndoMs); }

    void Begin()
    {
        panel.Shut();
        var box = TextBoxFinder.Start();        // looks while the microphone opens
        close.Stop();
        var d = new Dictation();
        var before = latest;                    // may still be writing its last words
        if (before != null) before.Cut.Set();
        d.LastWord = d.LastAudio = clock.ElapsedMilliseconds;
        try
        {
            d.Mic.Start(delegate(float[] a, int n)
            {
                float top = 0;
                for (int i = 0; i < n; i++) top = Math.Max(top, Math.Abs(a[i]));
                d.Loudest = Math.Max(d.Loudest, top);
                Interlocked.Exchange(ref d.LastAudio, clock.ElapsedMilliseconds);
                d.Session.Feed(a, n);
                wave.Hear(a, n);
            });
        }
        catch (Exception)
        {
            if (before == null) { wave.Begin(box(200)); Say("No microphone", "Connect one and try again", 4000); }
            return;
        }
        rest.Stop();
        latest = d;
        d.Session.OnText = delegate(string all)
        {
            all = TextFix.DropFillers(all);
            if (all == d.Heard) return;
            d.Heard = all;
            Interlocked.Exchange(ref d.LastWord, clock.ElapsedMilliseconds);
            Post(delegate { if (latest == d && d.Then != Then.Drop) wave.ShowText(all); });
        };
        d.Thread = new Thread(delegate() { Work(d, before); });
        d.Thread.IsBackground = true;
        d.Thread.Start();
        wave.Begin(box(200));
        Esc(true);
        watch.Start();
    }

    // Twice a second while listening: is it time to stop?
    void Watch()
    {
        var d = latest;
        if (d == null || d.Ending) return;
        long now = clock.ElapsedMilliseconds, silent = now - Interlocked.Read(ref d.LastWord);
        if (now - Interlocked.Read(ref d.LastAudio) > 2000) End(d, Then.Keep);      // unplugged, or the laptop slept
        else if (asr != null && silent > SilenceMs) End(d, Then.Keep);
        else if (d.Heard.Length == 0 && silent > DeafMs && d.Loudest < 0.0001f) wave.ShowText("Can't hear you. Is the mic muted?");
    }

    void End(Dictation d, Then then)
    {
        d.Ending = true;
        d.Then = then;
        watch.Stop();
        wave.StopListening();
        // Keep listening for a moment: people press the key on their last syllable.
        ThreadPool.QueueUserWorkItem(delegate { d.Cut.WaitOne(250); d.Mic.Stop(); d.Session.End(); });
    }

    void Work(Dictation d, Dictation before)
    {
        if (before != null) before.Thread.Join();
        bool failed = false;
        string text;
        try
        {
            text = TextFix.DropFillers(d.Session.Run(Model()));
        }
        catch (Exception) { failed = true; text = d.Heard; }        // keep what was heard until then
        // Words the previous dictation could not insert come first.
        if (before != null && before.Then == Then.Keep) text = (before.Left + " " + text).Trim();
        d.Heard = d.Left = text;

        if (failed) d.Then = d.Then == Then.Drop ? Then.Drop : Then.Keep;
        else if (d.Then == Then.Insert && text.Length > 0)
        {
            KeyTyper.WaitForKeys();
            var place = TextBoxFinder.Look(300);
            if (d.Then == Then.Insert)          // Esc may have come in the meantime
            {
                if (place.Target == Target.Fine) { KeyTyper.Put(TextFix.Fit(text, place.Before, place.After)); last = text; d.Left = ""; }
                else d.Then = Then.Keep;
                if (place.Target == Target.Admin) d.Hint = AdminApp;
            }
        }
        Post(delegate { Done(d, failed); });
    }

    void Done(Dictation d, bool failed)
    {
        if (!d.Ending) { d.Ending = true; watch.Stop(); d.Mic.Stop(); }
        if (latest != d) return;                // the next one has already started
        latest = null;
        rest.Start();
        if (d.Left.Length == 0)
        {
            if (failed) Say("Something went wrong", "Please try again", 4000);
            else Shut();
        }
        else if (d.Then == Then.Keep) Keep(d.Left, d.Hint);
        else if (close.Enabled) cancelled = d.Left;     // Drop, and there is still time to undo
    }

    // The words stay in the island until Ctrl+Space inserts them.
    void Keep(string text, string below)
    {
        close.Stop();
        if (!wave.Visible) wave.Begin(Rectangle.Empty);
        waiting = text;
        wave.Stay(text, below);
        Esc(true);
    }

    void InsertWaiting()
    {
        string text = waiting;
        waiting = null;
        inserting = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            KeyTyper.WaitForKeys();
            var place = TextBoxFinder.Look(300);
            // Pressed a second time, so a doubtful box gets the text as well.
            bool can = place.Target != Target.None && place.Target != Target.Admin;
            if (can) { KeyTyper.Put(TextFix.Fit(text, place.Before, place.After)); last = text; }
            Post(delegate
            {
                inserting = false;
                if (can) Shut();
                else Keep(text, place.Target == Target.Admin ? AdminApp : "Click a text box, then Ctrl+Space");
            });
        });
    }

    void Say(string words, string below, int ms)
    {
        wave.Stay(words, below);
        close.Stop();
        close.Interval = ms;
        close.Start();
    }

    void Shut()
    {
        close.Stop();
        wave.Finish();
        Esc(false);
    }

    // Runs something on the main thread.
    void Post(Action a)
    {
        try { BeginInvoke(a); }
        catch (InvalidOperationException) { }   // the app is quitting
    }

    // Loading takes a few seconds, so it happens when the app starts.
    Asr Model()
    {
        lock (loading)
        {
            if (asr == null) asr = new Asr(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "model"), 4);
            return asr;
        }
    }

    // Hands the memory back to Windows. The model stays loaded, and is read back in
    // within a fraction of a second when it is needed.
    void Rest()
    {
        if (latest == null) EmptyWorkingSet(Process.GetCurrentProcess().Handle);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr w, int id, int mods, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr w, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w, int msg, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);
}
