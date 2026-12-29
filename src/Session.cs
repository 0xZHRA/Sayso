// One dictation, from pressing Ctrl+Space to pressing it again.
// Audio comes in through Feed(). Two readers share the speech model: a quick one
// looks at the last few seconds, so words show up right away, and a careful one
// reads longer stretches now and then and at the end. The careful one decides
// what the final text is.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

public sealed class Session
{
    const int Rate = Asr.Rate;
    const double StepSeconds = 0.1;       // new audio needed before listening again
    const double Before = 0.3;            // silence added around the audio: without it the
    const double After = 0.4;             // model misses words at the edges, or everything
    const double Shortest = 0.5;          // anything shorter is an accidental double press
    const double Pause = 0.6;             // a pause this long is used to read carefully

    public Action<string> OnText = delegate { };   // everything said so far, for display

    readonly object gate = new object();
    float[] audio = new float[Rate * 60];
    int length;
    bool ended;

    readonly Reader quick = new Reader { Long = 2, Max = 2.8, Keep = 0.8, Recent = 0.4, Near = 1.6 };
    readonly Reader careful = new Reader { Long = 5, Max = 8, Keep = 3, Recent = 1.6, Near = 100 };

    public void Feed(float[] s, int n)
    {
        lock (gate)
        {
            if (ended) return;
            if (length + n > audio.Length) Array.Resize(ref audio, Math.Max(audio.Length * 2, length + n));
            Array.Copy(s, 0, audio, length, n);
            length += n;
            Monitor.PulseAll(gate);
        }
    }

    public void End()
    {
        lock (gate) { ended = true; Monitor.PulseAll(gate); }
    }

    // Runs until End() was called, then returns the final text: "" if nothing was
    // said, otherwise with a space at the end, ready for the next sentence.
    public string Run(Asr asr)
    {
        int end = 0;
        double lastSpeech = 0;            // end of the last word heard
        double carefulAt = 0;             // when the careful reader last ran
        while (true)
        {
            bool last;
            lock (gate)
            {
                while (!ended && length - end < (int)(StepSeconds * Rate)) Monitor.Wait(gate);
                last = ended;
                end = length;
            }
            double now = (double)end / Rate;
            if (last)
            {
                // Often the careful reader already read everything in the pause
                // before the key press. Then a quick look at the rest is enough.
                bool ready = false;
                if (carefulAt > lastSpeech + 0.3)
                {
                    var heard = Decode(asr, quick.Start, end, Before);
                    if (heard.Count > 0) quick.Read(heard);
                    ready = heard.Count > 0 && quick.Agrees(careful);
                }
                string all = (ready || ReadCarefully(asr, end) ? careful : quick).Text.Trim();
                OnText(all);
                return all.Length > 0 ? all + " " : "";
            }

            careful.SkipSilence(now, lastSpeech, 10, 4);
            quick.SkipSilence(now, lastSpeech, 3, 2.5);

            // The careful reader takes longer, so it preferably runs in a pause.
            double waiting = now - careful.Start;
            bool pause = lastSpeech > Math.Max(0, carefulAt - 0.3) && now - lastSpeech > (waiting > careful.Long ? 0.4 : Pause);
            if (pause || waiting > careful.Max && now - carefulAt > 2)
            {
                if (ReadCarefully(asr, end))
                {
                    careful.Settle(now);
                    quick.CopyFrom(careful);
                }
                carefulAt = now;
            }
            else
            {
                var heard = Decode(asr, quick.Start, end, Before);
                if (heard.Count > 0) quick.Read(heard);
            }

            if (quick.Words.Count > 0) lastSpeech = Math.Max(lastSpeech, quick.Words[quick.Words.Count - 1].End);
            // While talking, the model ends every guess with a full stop. Hide it
            // until there is a real pause.
            string text = quick.Text;
            OnText((now - lastSpeech < 0.9 ? text.TrimEnd('.', ',', '?', '!', ';', ':') : text).Trim());
            quick.Settle(now);
        }
    }

    // Now and then the model returns nothing at all for a stretch with speech in
    // it. Shifting the audio a little helps.
    bool ReadCarefully(Asr asr, int end)
    {
        var heard = Decode(asr, careful.Start, end, Before);
        if (heard.Count == 0 && quick.Words.Count > 0) heard = Decode(asr, careful.Start, end, 2 * Before);
        if (heard.Count == 0 && quick.Words.Count > 0) return false;
        careful.Read(heard);
        return true;
    }

    // Decodes the recording from `start` seconds up to sample `end`.
    List<Word> Decode(Asr asr, double start, int end, double before)
    {
        int from = Math.Min((int)(start * Rate), end);
        if (end - from < Rate / 10 || end < Shortest * Rate) return new List<Word>();
        int lead = (int)(before * Rate);
        var buf = new float[lead + end - from + (int)(After * Rate)];
        lock (gate) Array.Copy(audio, from, buf, lead, end - from);
        var words = asr.Decode(buf, buf.Length);
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            w.Start += (double)(from - lead) / Rate;
            w.End += (double)(from - lead) / Rate;
            words[i] = w;
        }
        return words;
    }
}

// Reads speech through a window that moves along: older words get settled, but
// their audio stays in the window for a while as context for what follows.
sealed class Reader
{
    public double Long;                   // window length to start looking for a pause to settle at
    public double Max;                    // settle even without a clear pause
    public double Keep;                   // settled audio to keep as context
    public double Recent;                 // younger words may still change
    public double Near;                   // settle no further back than this if possible

    public double Start;                  // where the window starts
    public List<Word> Words = new List<Word>();     // the words after the settled ones

    string settled = "";
    double cut;                           // words before this time are settled
    List<Word> context = new List<Word>();          // settled words still in the window
    string next = "";                     // the word after the cut, as heard with both sides around it

    public string Text
    {
        get
        {
            var sb = new StringBuilder(settled);
            foreach (var w in Words) Add(sb, w);
            return sb.ToString();
        }
    }

    static void Add(StringBuilder sb, Word w)
    {
        if (sb.Length > 0) sb.Append(' ');
        sb.Append(w.Text);
    }

    public void CopyFrom(Reader r)
    {
        Start = r.Start;
        Words = new List<Word>(r.Words);
        settled = r.settled;
        cut = r.cut;
        context = new List<Word>(r.context);
        next = r.next;
    }

    // Takes everything heard in the window and keeps what is not settled yet.
    public void Read(List<Word> heard)
    {
        heard.RemoveRange(0, Known(heard));
        Words = heard;
        if (Words.Count == 0) return;
        // The first word after a cut may have lost what came before it, and with
        // that its right capital or small letter.
        var w = Words[0];
        if (settled.EndsWith(".") || settled.EndsWith("?") || settled.EndsWith("!"))
            w.Text = char.ToUpperInvariant(w.Text[0]) + w.Text.Substring(1);
        else if (next.Length > 0 && Bare(next) == Bare(w.Text))
            w.Text = next[0] + w.Text.Substring(1);
        Words[0] = w;
    }

    // How many of the first words are settled already. The time of a word moves a
    // little from one decode to the next, so near the cut the words themselves are
    // compared as well. Going by time alone loses or doubles words there.
    int Known(List<Word> heard)
    {
        int known = 0;
        double best = double.MinValue;
        for (int k = 0; k <= heard.Count; k++)
        {
            double off = 0;
            if (k > 0 && heard[k - 1].Start > cut) off = heard[k - 1].Start - cut;
            if (k < heard.Count && heard[k].Start < cut) off = cut - heard[k].Start;
            double score = -2 * off;
            if (off < 0.7)
            {
                for (int i = 1; i <= 3; i++)
                    if (k >= i && context.Count >= i && Same(heard[k - i], context[context.Count - i])) score += i == 1 ? 1 : 0.5;
                if (k < heard.Count && Words.Count > 0 && Same(heard[k], Words[0])) score += 1;
            }
            if (score > best) { best = score; known = k; }
        }
        return known;
    }

    // True if r heard as many words, and the same last one.
    public bool Agrees(Reader r)
    {
        var a = Text.Split(' ');
        var b = r.Text.Split(' ');
        return a.Length == b.Length && Bare(a[a.Length - 1]) == Bare(b[b.Length - 1]);
    }

    static bool Same(Word a, Word b) { return Bare(a.Text) == Bare(b.Text); }

    static string Bare(string s)
    {
        return s.Trim('.', ',', '?', '!', ';', ':').ToLowerInvariant();
    }

    // Lets the window follow along when nobody speaks.
    public void SkipSilence(double now, double lastSpeech, double window, double silence)
    {
        if (Words.Count > 0 || now - Start < window || now - lastSpeech < silence) return;
        Start = cut = now - 1.5;
        context.Clear();
        next = "";
    }

    // Keeps the window short: settles older words, preferably up to a pause.
    public void Settle(double now)
    {
        if (Words.Count == 0 || now - Start < Long) return;
        int best = -1;
        double bestScore = 0;
        for (int i = 0; i + 1 < Words.Count; i++)
        {
            if (now - Words[i].End < Recent) break;
            double gap = Words[i + 1].Start - Words[i].End;
            char c = Words[i].Text[Words[i].Text.Length - 1];
            double score = gap + (c == '.' || c == '?' || c == '!' ? 0.4 : c == ',' ? 0.15 : 0);
            if (score >= bestScore || now - Words[i].End > Near) { bestScore = score; best = i; }
        }
        if (now - Words[Words.Count - 1].End > 2) { best = Words.Count - 1; bestScore = 1; }
        if (best < 0 || now - Start < Max && bestScore < 0.5) return;

        bool all = best + 1 == Words.Count;
        cut = all ? Words[best].End + 0.3 : (Words[best].End + Words[best + 1].Start) / 2;
        next = all ? "" : Words[best + 1].Text;
        var sb = new StringBuilder(settled);
        for (int i = 0; i <= best; i++) Add(sb, Words[i]);
        settled = sb.ToString();
        context.AddRange(Words.GetRange(0, best + 1));
        Words = Words.GetRange(best + 1, Words.Count - best - 1);

        // Start the next window at the clearest pause inside the kept context, but
        // keep at least two words: without any, the next word looks like the start
        // of a sentence.
        int first = 0;
        double widest = -1;
        for (int i = 1; i + 1 < context.Count; i++)
        {
            double gap = context[i].Start - context[i - 1].End;
            bool kept = context[i].Start > cut - Keep;
            if (!kept || gap >= widest) first = i;
            if (kept) widest = Math.Max(widest, gap);
        }
        if (first == 0) return;
        Start = Math.Max(Start, Math.Max(context[first].Start - 0.3, (context[first - 1].End + context[first].Start) / 2));
        context.RemoveRange(0, first);
    }
}