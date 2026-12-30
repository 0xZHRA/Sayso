// The two things Sayso remembers.
using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

public static class Settings
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    static readonly string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "microphone.txt");
    static string microphone;

    // The id Windows gives the microphone, or "" for the Windows default.
    public static string Microphone
    {
        get
        {
            if (microphone == null)
            {
                try { microphone = File.Exists(file) ? File.ReadAllText(file).Trim() : ""; }
                catch (Exception) { microphone = ""; }
            }
            return microphone;
        }
        set
        {
            microphone = value;
            try { if (value == "") File.Delete(file); else File.WriteAllText(file, value); }
            catch (Exception) { }           // a read-only folder: it holds until Sayso quits
        }
    }

    public static bool StartsWithWindows
    {
        get
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Run))
            {
                string s = k == null ? null : k.GetValue("Sayso") as string;
                if (s == null || !s.Trim('"').Equals(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return false;
            }
            // Task Manager and Windows Settings can turn it off here: an odd first byte.
            using (var k = Registry.CurrentUser.OpenSubKey(Approved))
            {
                var b = k == null ? null : k.GetValue("Sayso") as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Run))
            {
                if (value) k.SetValue("Sayso", "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue("Sayso", false);
            }
            using (var k = Registry.CurrentUser.OpenSubKey(Approved, true))
                if (k != null) k.DeleteValue("Sayso", false);
        }
    }
}
