// Small repairs to what was heard. Real words are never changed or removed.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public static class TextFix
{
    static readonly Regex Filler = new Regex(@"^(um+|uh+|uhm+|erm+)([,.?!;:]*)$", RegexOptions.IgnoreCase);

    // Words that are only capitalised because they start a sentence. Anything not
    // listed may be a name, so its capital stays.
    static readonly HashSet<string> Common = new HashSet<string>((
        "a about after again all also although always an and another any are as at back be because been before but by can could did do does " +
        "don't each either even every everything first for from get give go had has have he her here his how however if in instead into is isn't " +
        "it it's its just last let let's like look made make many maybe more most much my never next no not now of okay on once one only or other " +
        "our out over perhaps please probably really right same see she should since so some something sometimes still such take than thank that " +
        "that's the their them then there there's these they they're this those though through to today together too two under until up us use very " +
        "was we we're well were what what's when where which while who why will with without would yeah yes yet you you're your").Split(' '));

    // Drops "um" and "uh", and tidies the comma, full stop or capital they carried.
    public static string DropFillers(string s)
    {
        var kept = new List<string>();
        bool capital = false;
        foreach (string word in s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Filler.Match(word);
            if (!m.Success)
            {
                kept.Add(capital ? char.ToUpper(word[0]) + word.Substring(1) : word);
                capital = false;
                continue;
            }
            string mark = m.Groups[2].Value;
            int last = kept.Count - 1;
            bool starts = last < 0 || Ends(kept[last]);
            if (starts) { capital = true; continue; }
            if (mark.Length == 0) continue;
            if (mark == ",") kept[last] = kept[last].TrimEnd(',');                    // "was, um, thinking"
            else kept[last] = kept[last].TrimEnd(',', ';', ':') + mark;               // "and then um."
        }
        return string.Join(" ", kept.ToArray());
    }

    // Makes the text fit in at the cursor. before and after are the text around it,
    // or null if the app does not tell.
    public static string Fit(string s, string before, string after)
    {
        s = s.Trim();
        if (s.Length == 0) return s;
        if (before == null || after == null) return s + " ";

        string next = after.TrimStart(' ', '\u00a0');
        bool goesOn = next.Length > 0 && char.IsLower(next[0]);
        if (goesOn && s.EndsWith(".") && !s.EndsWith("..")) s = s.Substring(0, s.Length - 1);

        string line = before.TrimEnd(' ', '\u00a0');
        if (line.Length > 0 && !IsBreak(line[line.Length - 1]) && !Ends(line)) s = Lower(s);

        if (before.Length > 0)
        {
            char c = before[before.Length - 1];
            if (!char.IsWhiteSpace(c) && "([{<\u201c\u2018/\\@#-_".IndexOf(c) < 0 && !OpenQuote(before)) s = " " + s;
        }
        if (after.Length == 0 || IsBreak(after[0]) || char.IsLetterOrDigit(after[0]) || "([{\u201c".IndexOf(after[0]) >= 0) s += " ";
        return s;
    }

    static string Lower(string s)
    {
        int end = s.IndexOf(' ');
        string word = (end < 0 ? s : s.Substring(0, end)).Trim('.', ',', '?', '!', ';', ':').Replace('\u2019', '\'');
        return Common.Contains(word.ToLowerInvariant()) && !(word.Length > 1 && word == word.ToUpperInvariant())
            ? char.ToLower(s[0]) + s.Substring(1) : s;
    }

    static bool Ends(string s)
    {
        s = s.TrimEnd('"', '\'', ')', '\u201d', '\u2019');
        return s.Length > 0 && ".?!".IndexOf(s[s.Length - 1]) >= 0;
    }

    // A straight quote opens something if it follows a space or starts the text.
    static bool OpenQuote(string before)
    {
        char c = before[before.Length - 1];
        return (c == '"' || c == '\'') && (before.Length == 1 || char.IsWhiteSpace(before[before.Length - 2]));
    }

    static bool IsBreak(char c) { return c == '\r' || c == '\n' || c == '\v' || c == '\u2029'; }
}
