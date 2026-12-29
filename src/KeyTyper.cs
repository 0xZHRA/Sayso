// Puts the finished text into whatever text box has the cursor. The clipboard is
// never used. While you talk nothing is written: the words are only in the island.
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class KeyTyper
{
    // Waits until it is safe to type.
    public static void WaitForKeys()
    {
        // Ctrl is often still down from Ctrl+Space, and would turn letters into
        // shortcuts. With a mouse button held, the user may be selecting text.
        while (Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C) || Down(1) || Down(2) || Down(4)) Thread.Sleep(15);
    }

    public static void Put(string s) { if (!Insert(FocusedBox(), s)) Type(s); }

    // Standard Windows text boxes take the whole text at once, at the cursor.
    // False if this is another kind of box, or it did not take the text.
    public static bool Insert(IntPtr box, string s)
    {
        if (!IsStandard(box)) return false;
        if ((GetWindowLong(box, -16) & 0x800) != 0) return false;                  // read-only
        IntPtr before, after, selection, none;
        if (SendMessageTimeout(box, 0x0E, IntPtr.Zero, IntPtr.Zero, 2, 500, out before) == IntPtr.Zero) return false;
        if (SendMessageTimeout(box, 0xB0, IntPtr.Zero, IntPtr.Zero, 2, 500, out selection) == IntPtr.Zero) return false;
        // From here on the box has the text, even if it is slow to answer. Typing it
        // as well would put it in twice.
        if (SendText(box, 0xC2, new IntPtr(1), s, 2, 3000, out none) == IntPtr.Zero) return true;    // EM_REPLACESEL, can be undone
        if (SendMessageTimeout(box, 0x0E, IntPtr.Zero, IntPtr.Zero, 2, 500, out after) == IntPtr.Zero) return true;
        // Same length: the box ignored it, unless it replaced selected text of that length.
        long sel = selection.ToInt64() & 0xFFFFFFFF;
        return after != before || (sel & 0xFFFF) != (sel >> 16);
    }

    // Browsers and most modern apps only take text as key presses.
    static void Type(string s)
    {
        var keys = new Input[s.Length * 2];
        for (int i = 0; i < s.Length; i++)
        {
            keys[2 * i] = Key(s[i], 4);             // a character, whatever the keyboard language
            keys[2 * i + 1] = Key(s[i], 6);
        }
        SendInput(keys.Length, keys, Marshal.SizeOf(typeof(Input)));
    }

    public static bool IsStandard(IntPtr box)
    {
        return box != IntPtr.Zero && ClassOf(box).IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(100);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    public static IntPtr FocusedBox()
    {
        var g = new GuiInfo { size = Marshal.SizeOf(typeof(GuiInfo)) };
        return GetGUIThreadInfo(0, ref g) ? g.focus : IntPtr.Zero;
    }

    static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    static Input Key(char c, int flags) { return new Input { type = 1, scan = (short)c, flags = flags }; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(10)] public short scan;
        [FieldOffset(12)] public int flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct GuiInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menu, move, caret;
        public int left, top, right, bottom;
    }

    [DllImport("user32.dll")] static extern int SendInput(int n, Input[] keys, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref GuiInfo g);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr w, int msg, IntPtr a, IntPtr b, int flags, int ms, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendText(IntPtr w, int msg, IntPtr a, string b, int flags, int ms, out IntPtr result);
}
