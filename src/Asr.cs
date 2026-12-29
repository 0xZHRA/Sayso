// Thin wrapper around the sherpa-onnx speech engine (runs fully offline).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public struct Word
{
    public string Text;
    public double Start;   // seconds from the start of the decoded audio
    public double End;
}

public sealed class Asr : IDisposable
{
    public const int Rate = 16000;

    IntPtr rec;
    readonly List<IntPtr> strings = new List<IntPtr>();

    public Asr(string dir, int threads)
    {
        // Windows slows down programs that are not in front (to the efficiency
        // cores, at a low clock), which makes decoding 4 to 6 times slower.
        var full = new Throttling { version = 1, controlMask = 1 };
        SetProcessInformation(GetCurrentProcess(), 4, ref full, 12);
        // Every field of the native config is a pointer, int or float, so a flat
        // sequential struct has the same memory layout as the nested C one.
        var c = new Config();
        c.sample_rate = Rate;
        c.feature_dim = 80;
        c.tokens = S(Path.Combine(dir, "tokens.txt"));
        c.num_threads = threads;
        c.provider = S("cpu");
        c.decoding_method = S("greedy_search");
        c.t_encoder = S(Path.Combine(dir, "encoder.int8.onnx"));
        c.t_decoder = S(Path.Combine(dir, "decoder.int8.onnx"));
        c.t_joiner = S(Path.Combine(dir, "joiner.int8.onnx"));
        c.model_type = S("nemo_transducer");
        rec = SherpaOnnxCreateOfflineRecognizer(ref c);
        foreach (var p in strings) Marshal.FreeHGlobal(p);
        strings.Clear();
        if (rec == IntPtr.Zero) throw new Exception("The speech model could not be loaded from " + dir);
    }


    IntPtr S(string s)
    {
        var b = Encoding.UTF8.GetBytes(s + "\0");
        var p = Marshal.AllocHGlobal(b.Length);
        Marshal.Copy(b, 0, p, b.Length);
        strings.Add(p);
        return p;
    }

    static string Str(IntPtr p)
    {
        if (p == IntPtr.Zero) return "";
        int n = 0;
        while (Marshal.ReadByte(p, n) != 0) n++;
        var b = new byte[n];
        Marshal.Copy(p, b, 0, n);
        return Encoding.UTF8.GetString(b);
    }

    public List<Word> Decode(float[] samples, int count)
    {
        string text;
        return Decode(samples, count, out text);
    }

    public List<Word> Decode(float[] samples, int count, out string text)
    {
        var words = new List<Word>();
        IntPtr st = SherpaOnnxCreateOfflineStream(rec);
        try
        {
            SherpaOnnxAcceptWaveformOffline(st, Rate, samples, count);
            SherpaOnnxDecodeOfflineStream(rec, st);
            IntPtr rp = SherpaOnnxGetOfflineStreamResult(st);
            if (rp == IntPtr.Zero) { text = ""; return words; }
            var r = (Result)Marshal.PtrToStructure(rp, typeof(Result));
            text = Str(r.text).Trim();
            if (r.timestamps != IntPtr.Zero && r.count > 0)
            {
                var t = new float[r.count];
                Marshal.Copy(r.timestamps, t, 0, r.count);
                for (int i = 0; i < r.count; i++)
                {
                    string tok = Str(Marshal.ReadIntPtr(r.tokens_arr, i * IntPtr.Size)).Replace('\u2581', ' ');
                    bool starts = tok.StartsWith(" ") || words.Count == 0;
                    tok = tok.Trim();
                    if (starts) words.Add(new Word { Text = tok, Start = t[i], End = t[i] + 0.08 });
                    else
                    {
                        var w = words[words.Count - 1];
                        w.Text += tok;
                        // Punctuation is timed late, so it must not stretch the word.
                        if (tok.Length > 0 && char.IsLetterOrDigit(tok[0])) w.End = t[i] + 0.08;
                        words[words.Count - 1] = w;
                    }
                }
                words.RemoveAll(delegate(Word w) { return w.Text.Length == 0; });
            }
            SherpaOnnxDestroyOfflineRecognizerResult(rp);
        }
        finally { SherpaOnnxDestroyOfflineStream(st); }
        return words;
    }

    public void Dispose()
    {
        if (rec != IntPtr.Zero) SherpaOnnxDestroyOfflineRecognizer(rec);
        rec = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Config
    {
        public int sample_rate, feature_dim;
        public IntPtr t_encoder, t_decoder, t_joiner;
        public IntPtr paraformer, nemo_ctc;
        public IntPtr wh_encoder, wh_decoder, wh_language, wh_task;
        public int wh_tail, wh_tok_ts, wh_seg_ts;
        public IntPtr tdnn;
        public IntPtr tokens;
        public int num_threads, debug;
        public IntPtr provider, model_type, modeling_unit, bpe_vocab, telespeech;
        public IntPtr sv_model, sv_language; public int sv_itn;
        public IntPtr ms_pre, ms_enc, ms_unc, ms_cac, ms_mer;
        public IntPtr fr_enc, fr_dec;
        public IntPtr dolphin, zipformer_ctc;
        public IntPtr ca_enc, ca_dec, ca_src, ca_tgt; public int ca_pnc;
        public IntPtr wenet, omni, medasr;
        public IntPtr fa_enc, fa_llm, fa_emb, fa_tok, fa_sys, fa_usr;
        public int fa_max; public float fa_temp, fa_topp; public int fa_seed;
        public IntPtr fa_lang; public int fa_itn; public IntPtr fa_hot;
        public IntPtr fr_ctc;
        public IntPtr qw_conv, qw_enc, qw_dec, qw_tok;
        public int qw_total, qw_new; public float qw_temp, qw_topp; public int qw_seed;
        public IntPtr qw_hot;
        public IntPtr co_encoder, co_decoder, co_language; public int co_punct, co_itn;
        public IntPtr w2v, kaldi;
        public IntPtr lm_model; public float lm_scale;
        public IntPtr decoding_method; public int max_active_paths;
        public IntPtr hotwords_file; public float hotwords_score;
        public IntPtr rule_fsts, rule_fars; public float blank_penalty;
        public IntPtr hr_dict, hr_lex, hr_fst;
        public IntPtr fst_graph; public int fst_max_active;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Result
    {
        public IntPtr text, timestamps;
        public int count;
        public IntPtr tokens, tokens_arr;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Throttling { public int version, controlMask, stateMask; }
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int kind, ref Throttling t, int size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    const string Dll = "sherpa-onnx-c-api";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxCreateOfflineRecognizer(ref Config c);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineRecognizer(IntPtr r);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxCreateOfflineStream(IntPtr r);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineStream(IntPtr s);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxAcceptWaveformOffline(IntPtr s, int rate, float[] samples, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDecodeOfflineStream(IntPtr r, IntPtr s);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr SherpaOnnxGetOfflineStreamResult(IntPtr s);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void SherpaOnnxDestroyOfflineRecognizerResult(IntPtr r);
}
