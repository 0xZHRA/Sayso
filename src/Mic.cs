// Records the default Windows microphone at 16 kHz mono.
using System;
using System.Runtime.InteropServices;
using System.Threading;

public interface IMic
{
    void Start(Action<float[], int> onAudio);   // throws if there is no microphone
    void Stop();                                // returns after the last audio was delivered
}

public sealed class Mic : IMic
{
    const int Buffers = 25, Samples = 320;      // 20 ms each
    static readonly int HeaderSize = Marshal.SizeOf(typeof(WaveHdr));
    static readonly int FlagsOffset = (int)Marshal.OffsetOf(typeof(WaveHdr), "flags");

    IntPtr dev;
    readonly AutoResetEvent ready = new AutoResetEvent(false);
    readonly IntPtr[] headers = new IntPtr[Buffers];
    readonly IntPtr[] data = new IntPtr[Buffers];
    readonly short[] pcm = new short[Samples];
    readonly float[] samples = new float[Samples];
    Action<float[], int> onAudio;
    Thread thread;
    volatile bool stop;

    public void Start(Action<float[], int> onAudio)
    {
        this.onAudio = onAudio;
        var f = new WaveFormat { tag = 1, channels = 1, rate = Asr.Rate, bytesPerSec = Asr.Rate * 2, align = 2, bits = 16 };
        int e = waveInOpen(out dev, -1, ref f, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
        if (e != 0) throw new Exception("No microphone is available. Check that one is connected and allowed in Windows privacy settings.");
        for (int i = 0; i < Buffers; i++)
        {
            data[i] = Marshal.AllocHGlobal(Samples * 2);
            headers[i] = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new WaveHdr { data = data[i], length = Samples * 2 }, headers[i], false);
            waveInPrepareHeader(dev, headers[i], HeaderSize);
            waveInAddBuffer(dev, headers[i], HeaderSize);
        }
        waveInStart(dev);
        thread = new Thread(Loop);
        thread.IsBackground = true;
        thread.Priority = ThreadPriority.Highest;
        thread.Start();
    }

    void Loop()
    {
        int next = 0;
        while (!stop)
        {
            ready.WaitOne();
            while (!stop && Deliver(next))
            {
                waveInAddBuffer(dev, headers[next], HeaderSize);
                next = (next + 1) % Buffers;
            }
        }
        // Hands back every buffer, also the one that is only partly filled.
        waveInStop(dev);
        waveInReset(dev);
        for (int i = 0; i < Buffers; i++) Deliver((next + i) % Buffers);
        for (int i = 0; i < Buffers; i++)
        {
            waveInUnprepareHeader(dev, headers[i], HeaderSize);
            Marshal.FreeHGlobal(headers[i]);
            Marshal.FreeHGlobal(data[i]);
        }
        waveInClose(dev);
        ready.Close();
    }

    // Passes one buffer on, or returns false if it is not full yet.
    bool Deliver(int i)
    {
        var h = (WaveHdr)Marshal.PtrToStructure(headers[i], typeof(WaveHdr));
        if ((h.flags & 1) == 0) return false;           // WHDR_DONE
        int n = h.recorded / 2;
        Marshal.Copy(data[i], pcm, 0, n);
        for (int k = 0; k < n; k++) samples[k] = pcm[k] / 32768f;
        if (n > 0) onAudio(samples, n);
        Marshal.WriteInt32(headers[i], FlagsOffset, h.flags & ~1);
        return true;
    }

    public void Stop()
    {
        if (thread == null) return;
        stop = true;
        try { ready.Set(); } catch (ObjectDisposedException) { }
        thread.Join();
    }
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat { public short tag, channels; public int rate, bytesPerSec; public short align, bits, extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr { public IntPtr data; public int length, recorded; public IntPtr user; public int flags, loops; public IntPtr next, reserved; }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr dev, int id, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr dev, IntPtr h, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr dev, IntPtr h, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr dev, IntPtr h, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr dev);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr dev);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr dev);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr dev);
}
