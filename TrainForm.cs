// The voice training window. Records through the same recognizer that listens for the phrases.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Speech.Recognition;
using System.Windows.Forms;

class TrainForm : Form
{
    public const int Takes = 8;
    public static readonly string[] NotWake = {
        "Hey, how's it going?", "The clouds are out today.", "I asked Claude about it yesterday.",
        "Hey Google", "They closed the store early.", "What time is it?", "Hey, could you pass the salt?", "Okay, let's go." };
    public static readonly string[] NotEnd = {
        "Hey Claude", "Good idea, Claude.", "Good morning.", "I asked Claude about it yesterday.",
        "That was a good book.", "Could you close the door?", "Hey, how's it going?", "Okay, let's go." };

    readonly Label title = new Label(), prompt = new Label(), note = new Label();
    readonly ProgressBar bar = new ProgressBar();
    readonly Button main = new Button(), cancel = new Button();
    readonly string phrase, file;
    readonly string[] others;
    readonly List<float[][]> own = new List<float[][]>(), other = new List<float[][]>();
    readonly Timer gap = new Timer { Interval = 700 };
    SpeechRecognitionEngine engine;
    bool ready;

    public TrainForm(string phrase, string[] others, string file)
    {
        this.phrase = phrase;
        this.others = others;
        this.file = file;
        Text = "Train Always Voice";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.White;
        ClientSize = new Size(520, 270);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        title.SetBounds(24, 20, 472, 26);
        title.ForeColor = Color.FromArgb(80, 80, 80);
        prompt.SetBounds(24, 52, 472, 76);
        prompt.Font = new Font("Segoe UI Semibold", 19);
        prompt.TextAlign = ContentAlignment.MiddleLeft;
        note.SetBounds(24, 134, 472, 48);
        note.ForeColor = Color.FromArgb(80, 80, 80);
        bar.SetBounds(24, 190, 472, 8);
        bar.Maximum = Takes + others.Length;
        main.SetBounds(296, 218, 96, 34);
        cancel.SetBounds(400, 218, 96, 34);
        cancel.Text = "Cancel";
        cancel.Click += delegate { Close(); };
        main.Click += delegate { Begin(); };
        Controls.AddRange(new Control[] { title, prompt, note, bar, main, cancel });
        CancelButton = cancel;

        title.Text = "About a minute, in the room and at the distance you normally use";
        prompt.Text = "Teach it your \"" + phrase + "\"";
        note.Text = "Speak at your normal speed. Only sound features are saved on this PC, not recordings.";
        main.Text = "Start";
        gap.Tick += delegate { gap.Stop(); Ask(); };
        FormClosed += delegate { gap.Stop(); Release(); };
    }

    void Begin()
    {
        Release();
        own.Clear();
        other.Clear();
        engine = Wake.Create();
        try { engine.SetInputToDefaultAudioDevice(); }
        catch (InvalidOperationException) { Release(); note.Text = "No microphone found. Connect one and try again."; return; }
        engine.SpeechRecognized += delegate(object o, SpeechRecognizedEventArgs e) { Take(o, e.Result); };
        engine.SpeechRecognitionRejected += delegate(object o, SpeechRecognitionRejectedEventArgs e) { Take(o, e.Result); };
        engine.RecognizeAsync(RecognizeMode.Multiple);
        main.Visible = false;
        cancel.Text = "Cancel";
        Ask();
    }

    void Ask()
    {
        int n = own.Count, k = other.Count;
        bar.Value = n + k;
        if (n < Takes)
        {
            title.Text = "Part 1 of 2: say this at your normal speed (" + (n + 1) + " of " + Takes + ")";
            prompt.Text = "\"" + phrase + "\"";
        }
        else if (k < others.Length)
        {
            title.Text = "Part 2 of 2: now read these, so it learns what to ignore (" + (k + 1) + " of " + others.Length + ")";
            prompt.Text = others[k];
        }
        else { Finish(); return; }
        note.Text = "Listening...";
        ready = true;
    }

    // Runs on a recognizer thread.
    void Take(object source, RecognitionResult result)
    {
        float[][] f = VoicePrint.Features(result.Audio);
        try { BeginInvoke((Action)delegate { if (source == engine) Accept(f); }); }
        catch (InvalidOperationException) { }   // window closed meanwhile
    }

    void Accept(float[][] f)
    {
        if (!ready) return;
        bool first = own.Count < Takes;
        if (f == null) { note.Text = "That was very short. Please say it again."; return; }
        if (first && f.Length > 200) { note.Text = "That was too long. Say only \"" + phrase + "\"."; return; }
        ready = false;
        (first ? own : other).Add(f);
        note.Text = "Got it";
        gap.Start();
    }

    void Finish()
    {
        Release();
        bool lenient = file == VoicePrint.EndFile;
        VoicePrint v = VoicePrint.Train(own, other, lenient);
        bool good = v.Heard >= Takes - 2 && v.Confused <= (lenient ? 2 : 0);
        title.Text = "Recognized " + v.Heard + " of your " + Takes + " \"" + phrase + "\" recordings";
        Log.Write("Training \"" + phrase + "\": kept " + v.Kept + ", heard " + v.Heard + "/" + Takes + ", confused " + v.Confused + "/" + others.Length + ", cutoff " + v.Threshold.ToString("0.000"));
        if (good)
        {
            v.Save(file);
            prompt.Text = "Trained on your voice";
            note.Text = "Close this window and it takes effect.";
            cancel.Text = "Close";
        }
        else
        {
            prompt.Text = "That didn't come out clearly";
            note.Text = "Nothing was changed. Try again somewhere quieter, saying it the same way each time.";
        }
        main.Text = "Start over";
        main.Visible = true;
    }

    void Release()
    {
        ready = false;
        if (engine == null) return;
        SpeechRecognitionEngine e = engine;
        engine = null;
        e.RecognizeAsyncCancel();
        e.Dispose();
    }
}
