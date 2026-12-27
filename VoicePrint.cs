// Learns how one person says a phrase and scores new speech against those recordings.
// Stores only numeric sound features, never audio.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Recognition;

class VoicePrint
{
    const int Bands = 26, Coefs = 12, Dim = Coefs * 2, HopMs = 10, WindowMs = 25;
    public static readonly string WakeFile = Path.Combine(Log.Dir, "voiceprint.dat"), EndFile = Path.Combine(Log.Dir, "voiceprint-goodbye.dat");

    List<float[][]> templates = new List<float[][]>();
    float[] mean, dev;
    public float Threshold { get; private set; }
    public int Kept { get { return templates.Count; } }
    public int Heard { get; private set; }      // own recordings that pass, each scored without itself
    public int Confused { get; private set; }   // other sentences that would wrongly pass

    // Sound features for the spoken part of an utterance, one row per 10 ms. Null if there is too little speech.
    public static float[][] Features(RecognizedAudio audio)
    {
        if (audio == null || audio.Format.BitsPerSample != 16) return null;
        var ms = new MemoryStream();
        audio.WriteToAudioStream(ms);
        byte[] raw = ms.ToArray();
        int channels = audio.Format.ChannelCount, rate = audio.Format.SamplesPerSecond;
        var pcm = new double[raw.Length / 2 / channels];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = BitConverter.ToInt16(raw, i * 2 * channels);
        return Features(pcm, rate);
    }

    static float[][] Features(double[] pcm, int rate)
    {
        int win = rate * WindowMs / 1000, hop = rate * HopMs / 1000, size = 1;
        while (size < win) size *= 2;
        int frames = pcm.Length < win ? 0 : 1 + (pcm.Length - win) / hop;
        if (frames < 20) return null;

        double top = Math.Min(7000, rate / 2.0);
        Func<double, double> mel = f => 1127 * Math.Log(1 + f / 700);
        Func<double, double> hz = m => 700 * (Math.Exp(m / 1127) - 1);
        var edge = new double[Bands + 2];
        for (int b = 0; b < edge.Length; b++) edge[b] = hz(mel(100) + (mel(top) - mel(100)) * b / (Bands + 1)) * size / rate;

        var energy = new double[frames];
        var cep = new double[frames][];
        var re = new double[size];
        var im = new double[size];
        for (int t = 0; t < frames; t++)
        {
            Array.Clear(re, 0, size);
            Array.Clear(im, 0, size);
            double sum = 0;
            for (int i = 0; i < win; i++)
            {
                double x = pcm[t * hop + i] - 0.97 * (t * hop + i > 0 ? pcm[t * hop + i - 1] : 0);
                sum += x * x;
                re[i] = x * (0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (win - 1)));
            }
            energy[t] = Math.Log(sum / win + 1);
            Fft(re, im);
            var band = new double[Bands];
            for (int b = 0; b < Bands; b++)
            {
                double acc = 0;
                for (int k = (int)Math.Ceiling(edge[b]); k <= edge[b + 2] && k < size / 2; k++)
                {
                    double w = k <= edge[b + 1] ? (k - edge[b]) / (edge[b + 1] - edge[b]) : (edge[b + 2] - k) / (edge[b + 2] - edge[b + 1]);
                    acc += w * (re[k] * re[k] + im[k] * im[k]);
                }
                band[b] = Math.Log(acc + 1000);
            }
            cep[t] = new double[Coefs];
            for (int c = 0; c < Coefs; c++)
                for (int b = 0; b < Bands; b++) cep[t][c] += band[b] * Math.Cos(Math.PI * (c + 1) * (b + 0.5) / Bands);
        }

        double floor = energy.OrderBy(e => e).ElementAt(frames / 10), peak = energy.Max();
        double cut = floor + 0.35 * (peak - floor);
        int first = Array.FindIndex(energy, e => e > cut), end = Array.FindLastIndex(energy, e => e > cut);
        first = Math.Max(0, first - 3);
        end = Math.Min(frames - 1, end + 3);
        if (end - first < 20) return null;

        var rows = new float[end - first + 1][];
        for (int t = first; t <= end; t++)
        {
            var row = new float[Dim];
            double[] a = cep[Math.Max(0, t - 2)], z = cep[Math.Min(frames - 1, t + 2)];
            for (int c = 0; c < Coefs; c++) { row[c] = (float)cep[t][c]; row[Coefs + c] = (float)(z[c] - a[c]); }
            rows[t - first] = row;
        }
        return rows;
    }

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1)
            for (int k = 0; k < len / 2; k++)
            {
                double c = Math.Cos(-2 * Math.PI * k / len), s = Math.Sin(-2 * Math.PI * k / len);
                for (int i = k; i < n; i += len)
                {
                    int m = i + len / 2;
                    double r = re[m] * c - im[m] * s, q = re[m] * s + im[m] * c;
                    re[m] = re[i] - r; im[m] = im[i] - q;
                    re[i] += r; im[i] += q;
                }
            }
    }

    float[][] Normal(float[][] f)
    {
        return f.Select(r => r.Select((x, i) => (x - mean[i]) / dev[i]).ToArray()).ToArray();
    }

    // Best match of the whole template near the start of the utterance; words may follow it.
    static float Distance(float[][] t, float[][] u)
    {
        int n = t.Length, m = Math.Min(u.Length, 2 * n + 25);
        var prev = new float[m];
        var cur = new float[m];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < m; j++)
            {
                float best = i == 0 ? (j <= 25 ? 0 : float.MaxValue) : prev[j];
                if (i > 0 && j > 0 && prev[j - 1] < best) best = prev[j - 1];
                if (j > 0 && cur[j - 1] < best) best = cur[j - 1];
                if (best == float.MaxValue) { cur[j] = best; continue; }
                float d = 0;
                for (int k = 0; k < Dim; k++) { float x = t[i][k] - u[j][k]; d += x * x; }
                cur[j] = best + (float)Math.Sqrt(d / Dim);
            }
            float[] swap = prev; prev = cur; cur = swap;
        }
        return prev.Min() / n;
    }

    static float Closest(IEnumerable<float[][]> set, float[][] u)
    {
        return set.Select(t => Distance(t, u)).OrderBy(d => d).Take(3).Average();
    }

    public float Score(float[][] features) { return Closest(templates, Normal(features)); }
    public bool Matches(float[][] features) { return features != null && Score(features) <= Threshold; }

    public static VoicePrint Train(List<float[][]> phrase, List<float[][]> other, bool lenient)
    {
        var v = new VoicePrint { mean = new float[Dim], dev = new float[Dim] };
        List<float[]> rows = phrase.Concat(other).SelectMany(f => f).ToList();
        for (int i = 0; i < Dim; i++)
        {
            float avg = rows.Average(r => r[i]);
            v.mean[i] = avg;
            v.dev[i] = (float)Math.Sqrt(rows.Average(r => (r[i] - avg) * (r[i] - avg))) + 1e-3f;
        }
        List<float[][]> own = phrase.Select(v.Normal).ToList(), others = other.Select(v.Normal).ToList();

        // Drop recordings unlike the rest, such as a cough or a misread prompt.
        Func<float[][], float> fit = s => Closest(own.Where(o => o != s), s);
        List<float> fits = own.Select(fit).ToList();
        float typical = fits.OrderBy(x => x).ElementAt(fits.Count / 2);
        v.templates = own.Where((s, i) => fits[i] <= typical * 1.4f).ToList();

        List<float> good = v.templates.Select(s => Closest(v.templates.Where(o => o != s), s)).ToList();
        List<float> wrong = others.Select(o => Closest(v.templates, o)).ToList();
        float high = good.Max(), low = wrong.Min();
        v.Threshold = low > high ? Math.Min(high + 0.5f * (low - high), high * 1.2f) : low * 0.97f;
        if (lenient) v.Loosen();
        v.Heard = good.Count(g => g <= v.Threshold);
        v.Confused = wrong.Count(w => w <= v.Threshold);
        return v;
    }

    // For the goodbye phrase, a miss leaves the microphone on Claude while a false match only ends voice early.
    // So accept everything the user's own recordings span, apart from the oddest one.
    void Loosen()
    {
        List<float> own = templates.Select(s => Closest(templates.Where(o => o != s), s)).OrderByDescending(x => x).ToList();
        Threshold = Math.Max(Threshold, own[1] * 1.02f);
    }

    public void Save(string file)
    {
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write(1);
            w.Write(Dim);
            w.Write(Threshold);
            foreach (float x in mean.Concat(dev)) w.Write(x);
            w.Write(templates.Count);
            foreach (float[][] t in templates) { w.Write(t.Length); foreach (float[] r in t) foreach (float x in r) w.Write(x); }
        }
    }

    // Null when the user has not trained it, or the file is not usable.
    public static VoicePrint Load(string file, bool lenient)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                if (r.ReadInt32() != 1 || r.ReadInt32() != Dim) return null;
                Func<float[]> row = () => Enumerable.Range(0, Dim).Select(i => r.ReadSingle()).ToArray();
                var v = new VoicePrint { Threshold = r.ReadSingle(), mean = row(), dev = row() };
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) v.templates.Add(Enumerable.Range(0, r.ReadInt32()).Select(k => row()).ToArray());
                if (lenient) v.Loosen();
                return v;
            }
        }
        catch (IOException ex) { Log.Write("Could not read the voice training: " + ex.Message); return null; }
    }
}
