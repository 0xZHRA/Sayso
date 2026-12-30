// Asks Windows (UI Automation) about the focused text box: where it is, whether it
// can take text at all, and what is written around the cursor.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public enum Target { Fine, Doubtful, None, Admin }

public sealed class Place
{
    public Target Target = Target.Fine;      // when unsure, assume that typing works
    public string Before, After;             // null if the app does not tell
}

public static class TextBoxFinder
{
    // Starts looking. The result waits at most the given milliseconds, and is
    // empty if the box is unknown or the app takes too long to answer.
    public static Func<int, Rectangle> Start()
    {
        return Ask<Rectangle>(delegate(IntPtr uia, IntPtr el)
        {
            Rect r;
            if (Slot<GetRect>(el, 43)(el, out r) != 0) return Rectangle.Empty;       // CurrentBoundingRectangle
            if (r.right - r.left < 20 || r.bottom - r.top < 8) return Rectangle.Empty;
            return Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
        }, Rectangle.Empty, IntPtr.Zero);
    }

    public static Place Look(int ms)
    {
        IntPtr front = GetForegroundWindow();
        string c = KeyTyper.ClassOf(front);
        // The desktop, the taskbar, or nothing at all.
        if (front == IntPtr.Zero || c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return new Place { Target = Target.None };
        if (OutOfReach(front)) return new Place { Target = Target.Admin };
        return Look(IntPtr.Zero, ms);
    }

    // Windows silently drops what Sayso types into an app with higher rights than its own.
    public static bool OutOfReach(IntPtr window)
    {
        int id;
        GetWindowThreadProcessId(window, out id);
        IntPtr process = OpenProcess(0x1000, false, id);                             // may only ask about it
        if (process == IntPtr.Zero) return false;
        try { return Rights(process) > Rights(GetCurrentProcess()); }
        finally { CloseHandle(process); }
    }

    // The integrity level: 0x2000 for normal apps, 0x3000 as administrator, 0 if unknown.
    static int Rights(IntPtr process)
    {
        IntPtr token, label = Marshal.AllocHGlobal(128);
        int size;
        if (!OpenProcessToken(process, 8, out token)) token = IntPtr.Zero;
        try
        {
            if (token == IntPtr.Zero || !GetTokenInformation(token, 25, label, 128, out size)) return 0;
            return Marshal.ReadInt32(GetSidSubAuthority(Marshal.ReadIntPtr(label), 0));
        }
        finally { Marshal.FreeHGlobal(label); if (token != IntPtr.Zero) CloseHandle(token); }
    }

    // box: a window handle, or zero for whatever has the focus.
    public static Place Look(IntPtr box, int ms)
    {
        var p = Ask<Place>(delegate(IntPtr uia, IntPtr el) { return Describe(el); }, new Place(), box)(ms);
        if (p.Before == null && p.Target == Target.Fine) AskOldBox(box == IntPtr.Zero ? KeyTyper.FocusedBox() : box, p);
        return p;
    }

    // Older apps do not answer the way above, but their text boxes do when asked directly.
    static void AskOldBox(IntPtr box, Place p)
    {
        if (!KeyTyper.IsStandard(box)) return;
        IntPtr length, none;
        if (SendMessageTimeout(box, 0x0E, IntPtr.Zero, IntPtr.Zero, 2, 200, out length) == IntPtr.Zero || (long)length > 100000) return;
        var all = new StringBuilder((int)length + 1);
        int from, to;
        if (GetText(box, 0x0D, new IntPtr(all.Capacity), all, 2, 200, out none) == IntPtr.Zero) return;
        if (GetSelection(box, 0xB0, out from, out to, 2, 200, out none) == IntPtr.Zero) return;
        string s = all.ToString();
        // Rich text boxes count a line break as one character.
        if (KeyTyper.ClassOf(box).IndexOf("rich", StringComparison.OrdinalIgnoreCase) >= 0) s = s.Replace("\r\n", "\r");
        if (from < 0 || to < from || to > s.Length) return;
        p.Before = s.Substring(Math.Max(0, from - 40), Math.Min(40, from));
        p.After = s.Substring(to, Math.Min(40, s.Length - to));
    }

    static Place Describe(IntPtr el)
    {
        var p = new Place();
        int type;
        if (Slot<GetInt>(el, 21)(el, out type) == 0)                                 // CurrentControlType
        {
            // Buttons, check boxes, links, pictures, lists, menus, tabs, trees and so on.
            bool never = type == 50000 || type == 50002 || type == 50005 || type == 50006 || type >= 50007 && type <= 50015
                || type >= 50017 && type <= 50019 || type >= 50021 && type <= 50024;
            if (never) { p.Target = Target.None; return p; }
        }
        if (!TakesText(el)) p.Target = Target.Doubtful;

        IntPtr unk = IntPtr.Zero, pattern = IntPtr.Zero, list = IntPtr.Zero, range = IntPtr.Zero;
        try
        {
            if (Slot<GetPattern>(el, 16)(el, 10014, out unk) != 0 || unk == IntPtr.Zero) return p;
            var iid = new Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");              // IUIAutomationTextPattern
            if (Marshal.QueryInterface(unk, ref iid, out pattern) != 0) return p;
            int n;
            if (Slot<GetPointer>(pattern, 5)(pattern, out list) != 0 || list == IntPtr.Zero) return p;      // GetSelection
            if (Slot<GetInt>(list, 3)(list, out n) != 0 || n < 1) return p;
            if (Slot<GetPattern>(list, 4)(list, 0, out range) != 0 || range == IntPtr.Zero) return p;
            string before = Beside(range, true), after = Beside(range, false);
            if (before != null && after != null) { p.Before = before; p.After = after; }
        }
        finally { Free(range); Free(list); Free(pattern); Free(unk); }
        return p;
    }

    static bool TakesText(IntPtr el)
    {
        if (!true.Equals(Property(el, 30046))) return true;                          // ValueIsReadOnly
        // Windows also says read-only when the app gave no answer at all.
        if (true.Equals(Property(el, 30043))) return false;                          // IsValuePatternAvailable
        string framework = Property(el, 30024) as string;
        if (framework != "Chrome" && framework != "Gecko") return true;
        // On web pages that is either an editor, as in chat apps, or just a part of the page.
        string aria = Property(el, 30102) as string ?? "";
        return aria.Contains("multiline=true") && !aria.Contains("readonly=true");
    }

    static object Property(IntPtr el, int id)
    {
        IntPtr v = Marshal.AllocHGlobal(24);
        try
        {
            for (int i = 0; i < 24; i += 8) Marshal.WriteInt64(v, i, 0);
            if (Slot<GetValue>(el, 10)(el, id, v) != 0) return null;
            object o = Marshal.GetObjectForNativeVariant(v);
            VariantClear(v);
            return o;
        }
        finally { Marshal.FreeHGlobal(v); }
    }

    // Up to 40 characters before or after the selection.
    static string Beside(IntPtr selection, bool before)
    {
        IntPtr r = IntPtr.Zero, s = IntPtr.Zero;
        try
        {
            if (Slot<GetPointer>(selection, 3)(selection, out r) != 0 || r == IntPtr.Zero) return null;     // Clone
            int moved;
            // Collapse the copy to one end of the selection, then stretch it outwards.
            if (Slot<MoveTo>(r, 15)(r, before ? 1 : 0, selection, before ? 0 : 1) != 0) return null;
            if (Slot<MoveBy>(r, 14)(r, before ? 0 : 1, 0, before ? -40 : 40, out moved) != 0) return null;
            if (Slot<GetPattern>(r, 12)(r, 60, out s) != 0) return null;                                    // GetText
            return s == IntPtr.Zero ? "" : Marshal.PtrToStringBSTR(s);
        }
        finally { if (s != IntPtr.Zero) Marshal.FreeBSTR(s); Free(r); }
    }

    delegate T Question<T>(IntPtr uia, IntPtr element);

    // Other apps may answer slowly or never, so each question gets its own thread.
    static Func<int, T> Ask<T>(Question<T> question, T unknown, IntPtr window)
    {
        T answer = unknown;
        var t = new Thread(delegate()
        {
            IntPtr unk = IntPtr.Zero, uia = IntPtr.Zero, el = IntPtr.Zero;
            try
            {
                object o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e")));
                unk = Marshal.GetIUnknownForObject(o);
                var iid = new Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");          // IUIAutomation
                if (Marshal.QueryInterface(unk, ref iid, out uia) != 0) return;
                int hr = window == IntPtr.Zero ? Slot<GetPointer>(uia, 8)(uia, out el) : Slot<FromHandle>(uia, 6)(uia, window, out el);
                if (hr == 0 && el != IntPtr.Zero) answer = question(uia, el);
                GC.KeepAlive(o);
            }
            catch (Exception) { }
            finally { Free(el); Free(uia); Free(unk); }
        });
        t.IsBackground = true;
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        return delegate(int ms) { return t.Join(ms) ? answer : unknown; };
    }

    static void Free(IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); }

    static T Slot<T>(IntPtr obj, int index) where T : class
    {
        IntPtr table = Marshal.ReadIntPtr(obj);
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, index * IntPtr.Size), typeof(T)) as T;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int left, top, right, bottom; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPointer(IntPtr self, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FromHandle(IntPtr self, IntPtr window, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPattern(IntPtr self, int id, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetValue(IntPtr self, int id, IntPtr variant);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInt(IntPtr self, out int result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetRect(IntPtr self, out Rect r);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MoveTo(IntPtr self, int end, IntPtr other, int otherEnd);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MoveBy(IntPtr self, int end, int unit, int count, out int moved);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr w, int msg, IntPtr a, IntPtr b, int flags, int ms, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] static extern IntPtr GetText(IntPtr w, int msg, IntPtr size, StringBuilder s, int flags, int ms, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr GetSelection(IntPtr w, int msg, out int from, out int to, int flags, int ms, out IntPtr result);
    [DllImport("oleaut32.dll")] static extern int VariantClear(IntPtr v);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w, out int process);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int what, IntPtr buffer, int size, out int used);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid, int index);
}
