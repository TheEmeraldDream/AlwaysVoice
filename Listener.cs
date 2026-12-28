// Hears speech on this PC with the open-source Vosk recognizer, limited to the few phrases the app needs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

class Utterance
{
    public string[] Words;   // "[unk]" stands for anything outside the phrase list
    public double[] Sure;    // 0 to 1, one per word
    public double[] Pcm;     // the spoken part, 16 kHz
    public override string ToString() { return string.Join(" ", Words); }
}

class Listener : IDisposable
{
    public const int Rate = 16000;
    const int Bytes = 2, Chunk = Rate / 10 * Bytes;   // 100 ms

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetDllDirectory(string path);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_set_log_level(int level);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_model_new(string path);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float rate, string phrases);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_recognizer_set_words(IntPtr r, int on);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern int vosk_recognizer_accept_waveform(IntPtr r, byte[] data, int length);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_result(IntPtr r);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_partial_result(IntPtr r);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_final_result(IntPtr r);
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_recognizer_free(IntPtr r);

    [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Block, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)] struct WaveHeader { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, int device, ref WaveFormat f, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);

    // Repeating a phrase makes the recognizer favor it. The similar ones give it something else to choose.
    static readonly string[] Phrases = {
        "hey claude", "hey claude", "hey claude", "hey claude", "goodbye claude", "goodbye claude", "stop listening claude", "stop listening claude",
        "hey", "hey clown", "hey cloudy", "hey carl", "hey chloe", "hey claire", "hey guys", "hey dude", "hey google", "hey paul", "hey todd",
        "hey tom", "hey laura", "hey there", "okay claude", "i asked claude", "the clouds", "claude", "goodbye", "hey clyde", "hey close",
        "hey cloud", "hey claudia", "[unk]" };
    static readonly Regex Word = new Regex("\"conf\"\\s*:\\s*([\\d.]+),\\s*\"end\"\\s*:\\s*([\\d.]+),\\s*\"start\"\\s*:\\s*([\\d.]+),\\s*\"word\"\\s*:\\s*\"([^\"]*)\"");
    static readonly Regex Partial = new Regex("\"partial\"\\s*:\\s*\"([^\"]*)\"");
    static readonly object Gate = new object();
    static IntPtr model;

    readonly IntPtr recognizer;
    readonly List<byte> recent = new List<byte>();   // audio since the last result
    long recentStart;   // sample number of its first sample
    Thread thread;
    volatile bool stopping, failed;

    public event Action<string[]> Hearing;   // the words so far, ten times a second; both events run on the microphone thread
    public event Action<Utterance> Heard;    // after a pause
    public bool Failed { get { return failed; } }

    public Listener()
    {
        lock (Gate)
            if (model == IntPtr.Zero)
            {
                SetDllDirectory(Path.Combine(Log.Dir, "engine"));
                Environment.CurrentDirectory = Log.Dir;   // Vosk can't open a path with accented letters, so give it a relative one
                vosk_set_log_level(-1);
                model = vosk_model_new("model");
                if (model == IntPtr.Zero) throw new FileNotFoundException("The speech model is missing. Install Always Voice again.");
            }
        recognizer = vosk_recognizer_new_grm(model, Rate, "[" + string.Join(",", Phrases.Select(p => "\"" + p + "\"")) + "]");
        vosk_recognizer_set_words(recognizer, 1);
    }

    public void Feed(byte[] pcm, int length)
    {
        for (int i = 0; i < length; i++) recent.Add(pcm[i]);
        if (vosk_recognizer_accept_waveform(recognizer, pcm, length) == 1) Take(vosk_recognizer_result(recognizer));
        else if (Hearing != null) Hearing(Partial.Match(Text(vosk_recognizer_partial_result(recognizer))).Groups[1].Value.Split(' '));
        int extra = recent.Count - 30 * Rate * Bytes;
        if (extra > 0) Drop(extra);
    }

    // Ends the current utterance now, for tests that play a file.
    public void Flush() { Take(vosk_recognizer_final_result(recognizer)); }

    static string Text(IntPtr utf8) { return Marshal.PtrToStringAnsi(utf8); }

    void Drop(int bytes) { recent.RemoveRange(0, bytes); recentStart += bytes / Bytes; }

    void Take(IntPtr result)
    {
        Match[] m = Word.Matches(Text(result)).Cast<Match>().ToArray();
        if (m.Length > 0 && Heard != null)
        {
            Func<Match, int, double> number = (x, group) => double.Parse(x.Groups[group].Value, CultureInfo.InvariantCulture);
            int from = (int)((number(m[0], 3) - 0.3) * Rate - recentStart), to = (int)((number(m[m.Length - 1], 2) + 0.3) * Rate - recentStart);
            byte[] raw = recent.ToArray();
            from = Math.Max(0, from);
            to = Math.Min(raw.Length / Bytes, to);
            var pcm = new double[Math.Max(0, to - from)];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(raw, (from + i) * Bytes);
            Heard(new Utterance { Words = m.Select(x => x.Groups[4].Value).ToArray(), Sure = m.Select(x => number(x, 1)).ToArray(), Pcm = pcm });
        }
        int keep = Rate / 2 * Bytes;   // the next phrase may already have begun
        if (recent.Count > keep) Drop(recent.Count - keep);
    }

    // Listens to the default microphone until disposed. False if there is no usable one.
    public bool Start()
    {
        var format = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, BytesPerSecond = Rate * Bytes, Block = Bytes, Bits = 16 };
        var ready = new AutoResetEvent(false);
        IntPtr mic;
        if (waveInOpen(out mic, -1, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000) != 0) return false;
        thread = new Thread(delegate() { Record(mic, ready); }) { IsBackground = true, Name = "Microphone" };
        thread.Start();
        return true;
    }

    void Record(IntPtr mic, AutoResetEvent ready)
    {
        int size = Marshal.SizeOf(typeof(WaveHeader));
        var headers = new IntPtr[8];
        for (int i = 0; i < headers.Length; i++)
        {
            headers[i] = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new WaveHeader { Data = Marshal.AllocHGlobal(Chunk), Length = Chunk }, headers[i], false);
            if (waveInPrepareHeader(mic, headers[i], size) != 0 || waveInAddBuffer(mic, headers[i], size) != 0) failed = true;
        }
        if (waveInStart(mic) != 0) failed = true;
        var data = new byte[Chunk];
        int next = 0;
        while (!stopping && !failed)
        {
            if (!ready.WaitOne(3000)) { failed = true; break; }   // unplugged
            while (!stopping)
            {
                var h = (WaveHeader)Marshal.PtrToStructure(headers[next], typeof(WaveHeader));
                if ((h.Flags & 1) == 0) break;   // still recording
                Marshal.Copy(h.Data, data, 0, h.Recorded);
                if (waveInAddBuffer(mic, headers[next], size) != 0) { failed = true; break; }
                next = (next + 1) % headers.Length;
                if (h.Recorded > 0) Feed(data, h.Recorded);
            }
        }
        waveInReset(mic);
        foreach (IntPtr h in headers)
        {
            waveInUnprepareHeader(mic, h, size);
            Marshal.FreeHGlobal(((WaveHeader)Marshal.PtrToStructure(h, typeof(WaveHeader))).Data);
            Marshal.FreeHGlobal(h);
        }
        waveInClose(mic);
        ready.Close();
    }

    public void Dispose()
    {
        stopping = true;
        if (thread != null) thread.Join();
        vosk_recognizer_free(recognizer);
    }
}
