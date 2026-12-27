// AlwaysVoice: say "Hey Claude" to start voice mode in the Claude desktop app.
// The wake phrase is matched on this PC by Windows' offline recognizer; audio is never saved or sent.
// It then presses Claude's own "Use voice mode" button, ends voice after a quiet minute, and
// asks the Windows audio engine who is using the microphone to know when to pause and resume.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

static class Log
{
    static readonly object Gate = new object();
    public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string File = Path.Combine(Dir, "AlwaysVoice.log");
    public static void Write(string s)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s;
        Console.WriteLine(line);
        lock (Gate)
        {
            try
            {
                if (System.IO.File.Exists(File) && new FileInfo(File).Length > 500000) System.IO.File.Delete(File);
                System.IO.File.AppendAllText(File, line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

// Core Audio: the live list of which processes are capturing from which input device.
static class Mic
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, IntPtr c);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, IntPtr c);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(IntPtr p);
        [PreserveSig] int SetDisplayName(IntPtr p, IntPtr c);
        [PreserveSig] int GetIconPath(IntPtr p);
        [PreserveSig] int SetIconPath(IntPtr p, IntPtr c);
        [PreserveSig] int GetGroupingParam(IntPtr p);
        [PreserveSig] int SetGroupingParam(IntPtr p, IntPtr c);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr p);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr p);
        [PreserveSig] int GetSessionIdentifier(IntPtr p);
        [PreserveSig] int GetSessionInstanceIdentifier(IntPtr p);
        [PreserveSig] int GetProcessId(out int pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }

    static readonly string[] DefaultIgnore = { "NVIDIA Broadcast", "lghub_agent", "AlwaysVoice" };

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void Free(object o) { if (o != null) Marshal.ReleaseComObject(o); }

    // Names (without .exe) of every process with an active capture stream.
    // Throws if Windows cannot be asked: "unknown" must never look like "nobody".
    public static HashSet<string> Users() { return Sessions(1, 0f); }

    // True while Claude's own voice is audible.
    public static bool ClaudeSpeaking() { return Sessions(0, 0.001f).Contains("claude"); }

    static HashSet<string> Sessions(int flow, float minPeak)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var en = (IMMDeviceEnumerator)new DeviceEnumerator();
        IMMDeviceCollection devices = null;
        try
        {
            Check(en.EnumAudioEndpoints(flow, 1, out devices));   // active devices only
            int count; Check(devices.GetCount(out count));
            for (int i = 0; i < count; i++)
            {
                IMMDevice device = null; object manager = null; IAudioSessionEnumerator sessions = null;
                try
                {
                    Check(devices.Item(i, out device));
                    Guid iid = typeof(IAudioSessionManager2).GUID;
                    if (device.Activate(ref iid, 23, IntPtr.Zero, out manager) < 0) continue;   // unplugged meanwhile
                    Check(((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions));
                    int n; Check(sessions.GetCount(out n));
                    for (int j = 0; j < n; j++)
                    {
                        object o;
                        if (sessions.GetSession(j, out o) < 0) continue;
                        try
                        {
                            var c = (IAudioSessionControl2)o;
                            int state, pid;
                            if (c.GetState(out state) < 0 || state != 1 || c.GetProcessId(out pid) < 0 || pid == 0) continue;
                            float peak;
                            if (minPeak > 0 && (((IAudioMeterInformation)o).GetPeakValue(out peak) < 0 || peak < minPeak)) continue;
                            try { using (Process p = Process.GetProcessById(pid)) names.Add(p.ProcessName); }
                            catch (ArgumentException) { }   // already exited
                        }
                        finally { Free(o); }
                    }
                }
                finally { Free(sessions); Free(manager); Free(device); }
            }
        }
        finally { Free(devices); Free(en); }
        return names;
    }

    public static bool ClaudeInUse() { return Users().Contains("claude"); }

    static HashSet<string> Ignored()
    {
        var set = new HashSet<string>(DefaultIgnore, StringComparer.OrdinalIgnoreCase);
        string f = Path.Combine(Log.Dir, "ignore.txt");
        try
        {
            if (File.Exists(f))
                foreach (string l in File.ReadAllLines(f))
                    if (l.Trim().Length > 0 && !l.StartsWith("#"))
                        set.Add(l.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? l.Trim().Substring(0, l.Trim().Length - 4) : l.Trim());
        }
        catch (IOException) { }
        return set;
    }

    // Name of another app that is using the microphone, or null.
    public static string OtherApp()
    {
        HashSet<string> ignore = Ignored();
        return Users().FirstOrDefault(n => !ignore.Contains(n) && !n.Equals("claude", StringComparison.OrdinalIgnoreCase));
    }
}

static class Claude
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    public const string CodeStart = "Talk to Claude";   // the voice button in Code sessions
    static readonly string[] StartNames = { "Use voice mode", CodeStart };
    static readonly string[] EndNames = { "End voice mode" };
    static readonly string[] CallNames = { "End call" };   // shown only for calls in Code sessions; pressed only when the user clicks the desktop button

    static HashSet<int> Pids()
    {
        var set = new HashSet<int>();
        foreach (Process p in Process.GetProcessesByName("claude")) { set.Add(p.Id); p.Dispose(); }
        return set;
    }

    public static bool IsForeground()
    {
        uint pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        return Pids().Contains((int)pid);
    }

    public static FocusKeeper KeepBehind() { HashSet<int> pids = Pids(); return new FocusKeeper(pid => pids.Contains(pid) || Pids().Contains(pid)); }

    public static void OpenNewChat()
    {
        using (Process.Start(new ProcessStartInfo("claude://claude.ai/new?surface=chat") { UseShellExecute = true })) { }
    }

    // Claude's open window, minimized or not. Null when it is closed.
    static AutomationElement Window()
    {
        HashSet<int> pids = Pids();
        try
        {
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
                if (pids.Contains(w.Current.ProcessId) && w.Current.ClassName == "Chrome_WidgetWin_1") return w;
        }
        catch (ElementNotAvailableException) { }
        return null;
    }
    public static bool IsOpen() { return Window() != null; }

    // True if the open screen has somewhere to type, so replacing it could lose the user's place.
    public static bool ShowsTextBox()
    {
        AutomationElement w = Window();
        try { return w != null && w.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)) != null; }
        catch (ElementNotAvailableException) { return true; }
    }

    // Shows Claude's window as it is, without changing what is open in it.
    public static void BringForward()
    {
        AutomationElement w = Window();
        if (w == null) return;
        IntPtr h = new IntPtr(w.Current.NativeWindowHandle);
        if (IsIconic(h)) ShowWindow(h, 9);
        uint pid, front = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
        AttachThreadInput(me, front, true);
        SetForegroundWindow(h);
        AttachThreadInput(me, front, false);
    }

    public static List<AutomationElement> Buttons()
    {
        var found = new List<AutomationElement>();
        HashSet<int> pids = Pids();
        var isButton = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        AutomationElementCollection windows;
        try { windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition); }
        catch (ElementNotAvailableException) { return found; }
        foreach (AutomationElement w in windows)
        {
            try
            {
                if (!pids.Contains(w.Current.ProcessId)) continue;
                var cache = new CacheRequest();
                cache.Add(AutomationElement.NameProperty);
                cache.Add(AutomationElement.IsEnabledProperty);
                using (cache.Activate())
                    foreach (AutomationElement b in w.FindAll(TreeScope.Descendants, isButton)) found.Add(b);
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
        }
        return found;
    }

    static AutomationElement Pick(List<AutomationElement> all, string[] names)
    {
        return all.FirstOrDefault(b => b.Cached.IsEnabled && names.Contains(b.Cached.Name, StringComparer.OrdinalIgnoreCase));
    }
    public static AutomationElement StartIn(List<AutomationElement> all) { return Pick(all, StartNames); }
    public static AutomationElement EndIn(List<AutomationElement> all) { return InCall(all) ? null : Pick(all, EndNames) ?? StopBesideMic(all); }
    public static bool InCall(List<AutomationElement> all) { return Pick(all, CallNames) != null; }
    public static AutomationElement CallEndIn(List<AutomationElement> all) { return Pick(all, CallNames); }
    public static AutomationElement UnmuteButton() { return Pick(Buttons(), new[] { "Turn on microphone" }); }
    public static AutomationElement MuteIn(List<AutomationElement> all) { return Pick(all, new[] { "Turn off microphone" }); }
    public static AutomationElement MuteButton() { return MuteIn(Buttons()); }

    // In a chat, voice mode ends with a button named only "Stop", like the one that stops a reply.
    // Accept it only from the small group that also holds the microphone button.
    static AutomationElement StopBesideMic(List<AutomationElement> all)
    {
        AutomationElement mic = Pick(all, new[] { "Turn off microphone", "Turn on microphone" });
        if (mic == null) return null;
        var isButton = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        try
        {
            AutomationElement up = mic;
            for (int i = 0; i < 6; i++)
            {
                up = TreeWalker.RawViewWalker.GetParent(up);
                if (up == null) return null;
                List<AutomationElement> group = up.FindAll(TreeScope.Descendants, isButton).Cast<AutomationElement>().ToList();
                if (group.Count > 4) return null;
                List<AutomationElement> stops = group.Where(b => b.Current.Name == "Stop").ToList();
                if (stops.Count == 1) return stops[0];
                if (stops.Count > 1) return null;
            }
        }
        catch (ElementNotAvailableException) { }
        catch (COMException) { }
        return null;
    }
    public static AutomationElement StartButton() { return StartIn(Buttons()); }
    public static AutomationElement EndButton() { return EndIn(Buttons()); }

    public static bool Press(AutomationElement b)
    {
        try { ((InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); return true; }
        catch (InvalidOperationException) { return false; }   // includes ElementNotAvailable/NotEnabled
        catch (COMException) { return false; }
    }
}

// Matches a few fixed phrases with Windows' offline speech recognizer.
class Wake
{
    static readonly CultureInfo English = new CultureInfo("en-US");
    static readonly string[] WakeWords = { "hey Claude", "hey Clawed" };
    static readonly string[] EndWords = { "goodbye Claude", "stop listening Claude" };
    // Similar phrases for the recognizer to choose instead, so they don't trigger a wake.
    static readonly string[] Decoys = {
        "hey", "hey Claudia", "hey clown", "hey cloudy", "hey Carl", "hey Chloe", "hey Claire",
        "hey guys", "hey dude", "hey Google", "hey Siri", "hey Paul", "hey Todd", "hey Tom", "hey Laura", "hey there",
        "I closed", "they closed", "okay Claude", "I asked Claude", "the clouds" };

    SpeechRecognitionEngine engine;
    VoicePrint wakePrint, endPrint;
    volatile bool woke, ended, failed;
    public volatile bool Busy;   // Claude is listening, so only the goodbye phrase matters
    long lastSpeech = DateTime.UtcNow.Ticks;
    readonly AutoResetEvent signal;

    public Wake(AutoResetEvent s) { signal = s; }
    public bool Running { get { return engine != null; } }
    public DateTime LastSpeech { get { return new DateTime(Interlocked.Read(ref lastSpeech), DateTimeKind.Utc); } }
    public bool TakeWake() { bool w = woke; woke = false; return w; }
    public bool TakeEnd() { bool e = ended; ended = false; return e; }

    public static bool Sure(RecognitionResult q)
    {
        return q.Grammar.Name != "decoy" && q.Confidence >= (q.Grammar.Name == "end" ? 0.75f : 0.60f);
    }

    static Grammar Phrases(string name, string[] words, bool more)
    {
        var g = new GrammarBuilder(new Choices(words)) { Culture = English };
        if (more) g.AppendWildcard();
        return new Grammar(g) { Name = name, Priority = more ? 5 : 10 };
    }

    public static SpeechRecognitionEngine Create()
    {
        var e = new SpeechRecognitionEngine(English);
        // Otherwise Windows drifts toward every voice it hears, TV included, and saves that to the user's speech profile.
        e.UpdateRecognizerSetting("AdaptationOn", 0);
        e.UpdateRecognizerSetting("PersistedBackgroundAdaptation", 0);
        e.LoadGrammar(Phrases("wake", WakeWords, false));
        e.LoadGrammar(Phrases("wake", WakeWords, true));
        e.LoadGrammar(Phrases("end", EndWords, false));
        e.LoadGrammar(Phrases("decoy", Decoys, false));
        return e;
    }

    // Keeps the recognizer running on the default microphone. False if there is no usable one.
    public bool Ensure()
    {
        if (engine != null && !failed) return true;
        Stop();
        SpeechRecognitionEngine e = Create();
        try { e.SetInputToDefaultAudioDevice(); }
        catch (InvalidOperationException) { e.Dispose(); return false; }
        e.SpeechDetected += delegate { Interlocked.Exchange(ref lastSpeech, DateTime.UtcNow.Ticks); };
        e.SpeechRecognized += delegate(object o, SpeechRecognizedEventArgs a)
        {
            string name = a.Result.Grammar.Name;
            if (!(name == "end" && Sure(a.Result)) && SoundsLikeUser(a.Result)) return;
            if (name == "decoy") return;
            if (!Sure(a.Result)) { Log.Write("Ignored a possible \"" + name + "\" phrase, confidence " + a.Result.Confidence.ToString("0.00")); return; }
            if (name == "wake") woke = true; else ended = true;
            signal.Set();
        };
        e.SpeechRecognitionRejected += delegate(object o, SpeechRecognitionRejectedEventArgs a) { SoundsLikeUser(a.Result); };
        e.RecognizeCompleted += delegate(object o, RecognizeCompletedEventArgs a) { if (a.Error != null || a.InputStreamEnded) failed = true; };
        wakePrint = VoicePrint.Load(VoicePrint.WakeFile, false);
        endPrint = VoicePrint.Load(VoicePrint.EndFile, true);
        failed = false;
        engine = e;
        e.RecognizeAsync(RecognizeMode.Multiple);
        return true;
    }

    // Compares against the user's own recordings and signals a match.
    bool SoundsLikeUser(RecognitionResult q)
    {
        bool busy = Busy;
        VoicePrint print = busy ? endPrint : wakePrint;
        string phrase = busy ? "goodbye" : "wake";
        if (print == null) return false;
        float[][] f = VoicePrint.Features(q.Audio);
        if (f == null) return false;
        float score = print.Score(f);
        float rival = busy || endPrint == null ? float.MaxValue : endPrint.Score(f);
        if (score <= print.Threshold && rival < score)
        {
            Log.Write("Not a wake phrase: " + score.ToString("0.000") + ", but closer to goodbye at " + rival.ToString("0.000"));
            return false;
        }
        if (score <= print.Threshold)
        {
            Log.Write("Matched your " + phrase + " phrase, " + score.ToString("0.000") + " (cutoff " + print.Threshold.ToString("0.000") + ")");
            if (busy) ended = true; else woke = true;
            signal.Set();
            return true;
        }
        if (score <= print.Threshold * 1.15f) Log.Write("Close to your " + phrase + " phrase, " + score.ToString("0.000") + " (cutoff " + print.Threshold.ToString("0.000") + ")");
        return false;
    }

    public void Stop()
    {
        if (engine == null) return;
        engine.RecognizeAsyncCancel();
        engine.Dispose();
        engine = null;
        woke = ended = false;
    }
}

enum State { Starting, Listening, Paused, Waiting, Retrying }

class Keeper
{
    static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);
    const string Ready = "Say \"Hey Claude\"";

    public event Action<State, string> Changed;
    readonly AutoResetEvent signal = new AutoResetEvent(false);
    readonly Wake wake;
    volatile bool paused, locked, stopping, training, clicked;
    volatile bool rest;   // started from the button while paused, so pause again afterwards
    bool engaged;   // a voice session started by the wake phrase is on
    int gone, ticks;
    string ending;   // why voice is being turned off; kept until it really is
    DateTime otherSeen = DateTime.MinValue, lastActive;
    string last = "";

    public Keeper() { wake = new Wake(signal); }
    public bool Paused { get { return paused; } set { rest = false; paused = value; signal.Set(); } }
    public void Click() { clicked = true; signal.Set(); }
    public bool Training { set { training = value; signal.Set(); } }
    public bool Locked { set { locked = value; signal.Set(); } }

    void Set(State s, string text)
    {
        if (last == s + text) return;
        last = s + text;
        Log.Write(s + ": " + text);
        if (Changed != null) Changed(s, text);
    }

    public void Run()
    {
        while (!stopping)
        {
            try { Tick(); }
            catch (Exception ex) { Log.Write("Error: " + ex.GetType().Name + ": " + ex.Message); }
            signal.WaitOne(1000);
        }
        wake.Stop();
        if (engaged) Finish("Exiting");
    }
    public void Stop() { stopping = true; signal.Set(); }

    void Tick()
    {
        bool click = clicked;
        clicked = false;
        if (click && paused) { rest = true; paused = false; }
        else if (rest && !engaged) { rest = false; paused = true; }

        string other = Mic.OtherApp();
        if (other != null) otherSeen = DateTime.UtcNow;
        bool settling = !click && DateTime.UtcNow - otherSeen < TimeSpan.FromSeconds(5);

        string hold = paused ? "Paused by you"
                    : locked ? "PC is locked"
                    : training ? "Training your voice"
                    : other != null ? other + " is using the microphone"
                    : settling ? "Microphone just freed up" : null;
        if (hold != null)
        {
            wake.Stop();
            if (click) { Log.Write("Ignored the button: " + hold); SystemSounds.Hand.Play(); }
            if (engaged) Finish(hold);
            else Set(State.Paused, hold);
            return;
        }
        if (!wake.Ensure()) { Set(State.Retrying, "No microphone found"); return; }

        bool on = Mic.ClaudeInUse();
        wake.Busy = on;
        bool said = wake.TakeWake(), bye = wake.TakeEnd();
        AutomationElement hangUp = click && on ? Claude.CallEndIn(Claude.Buttons()) : null;
        if (hangUp != null)
        {
            engaged = false;
            Log.Write("You clicked the button, ending the call: " + Claude.Press(hangUp));
            return;
        }
        if (click && (on || engaged)) { engaged = true; Finish("You clicked the button"); clicked = false; return; }
        if (engaged) { Watch(on, bye); return; }
        if (on) { Set(State.Listening, "Claude is listening"); return; }
        if (click) Log.Write("Button clicked");
        if (said || click) { SystemSounds.Asterisk.Play(); Engage(); clicked = false; return; }   // drop clicks made while it was starting
        Set(State.Waiting, Ready);
    }

    void Watch(bool on, bool bye)
    {
        if (wake.LastSpeech > lastActive) lastActive = wake.LastSpeech;
        if (Mic.ClaudeSpeaking()) lastActive = DateTime.UtcNow;
        if (bye) ending = "You said goodbye";
        else if (ending == null && DateTime.UtcNow - lastActive > Quiet) ending = "Quiet for a minute";
        if (ending != null) { Finish(ending); return; }

        // The user moved on to a call of their own: leave it alone from here on.
        if (++ticks % 3 == 0 && Claude.InCall(Claude.Buttons())) { Release(); return; }

        // Ended from inside Claude. Buttons vanish briefly while screens change, so check a few times.
        gone = on || Claude.EndButton() != null ? 0 : gone + 1;
        if (gone >= 3) { engaged = false; Log.Write("Voice off: ended in Claude"); Set(State.Waiting, Ready); return; }
        Set(State.Listening, "Claude is listening");
    }

    void Release()
    {
        engaged = false;
        Log.Write("You started a call yourself, leaving it alone");
    }

    void Finish(string why)
    {
        if (Claude.InCall(Claude.Buttons())) { Release(); return; }
        if (End()) { engaged = false; Log.Write("Voice off: " + why); }
        else { ending = why; Set(State.Retrying, "MIC STILL ON, turning it off: " + why); }
    }

    public bool Engage()
    {
        gone = 0;
        ending = null;
        lastActive = DateTime.UtcNow;
        FocusKeeper focus = Claude.KeepBehind();
        lastMove = null;
        Stopwatch clock = Stopwatch.StartNew();

        // The microphone is free, so a call still on screen is over, muted or closing. Give it a moment to clear.
        for (int i = 0; i < 6 && Claude.InCall(Claude.Buttons()); i++)
        {
            if (i == 0) Log.Write("A finished or muted call is still on screen, waiting for it to clear");
            Thread.Sleep(500);
            if (Mic.ClaudeInUse()) { Log.Write("Ignored the wake phrase: you're on a call"); return false; }
        }

        string problem = "";
        for (int attempt = 1; attempt <= 3 && !Blocked(); attempt++)
        {
            // Claude can stall while hidden, so only the first attempt keeps it in the background.
            bool hidden = attempt == 1;
            AutomationElement start = FindStart(focus, hidden);
            if (Blocked()) break;
            bool code = start != null && start.Cached.Name == Claude.CodeStart;
            if (start == null) problem = "voice button not found";
            else if (!Claude.Press(start)) problem = "voice button could not be pressed";
            else
            {
                engaged = true;
                Log.Write("Start " + attempt + ": pressed the voice button at " + clock.ElapsedMilliseconds + " ms");
                if (WaitForMic(focus, hidden))
                {
                    lastActive = DateTime.UtcNow;
                    Set(State.Listening, "Claude is listening");
                    Log.Write("Start " + attempt + ": voice on after " + clock.ElapsedMilliseconds + " ms");
                    if (code) { engaged = false; Log.Write("Continuing your open Code session"); }   // calls there are the user's own to end
                    for (int i = 0; i < 5; i++) { GiveBack(focus); Thread.Sleep(100); }
                    return true;
                }
                problem = "microphone did not come on";
                engaged = !End();
            }
            Log.Write("Start " + attempt + " failed after " + clock.ElapsedMilliseconds + " ms: " + problem);
        }
        GiveBack(focus);
        if (engaged) ending = "Voice mode did not start";
        if (Blocked()) return false;
        SystemSounds.Hand.Play();
        Set(State.Retrying, "Voice mode did not start: " + problem);
        return false;
    }

    string lastMove;
    void GiveBack(FocusKeeper focus)
    {
        string did = focus.GiveBack();
        if (did != null && did != lastMove) Log.Write("Claude's window: " + did);
        if (did != null) lastMove = did;
    }

    // Continues whatever is open in Claude. Opens a new chat only if Claude is closed or shows no chat.
    AutomationElement FindStart(FocusKeeper focus, bool hidden)
    {
        bool open = Claude.IsOpen();
        if (open && !hidden) Claude.BringForward();
        if (!open || !hidden && Claude.StartButton() == null && !Claude.ShowsTextBox())
        {
            Set(State.Starting, "Opening a new Claude chat");
            Claude.OpenNewChat();
            open = false;
        }
        Stopwatch wait = Stopwatch.StartNew();
        do
        {
            List<AutomationElement> all = Claude.Buttons();
            AutomationElement start = Claude.InCall(all) || Claude.EndIn(all) != null ? Claude.UnmuteButton() : Claude.StartIn(all);
            if (start != null) return start;
            for (int k = 0; k < 3; k++) { Thread.Sleep(100); if (hidden) GiveBack(focus); }
        }
        while (wait.ElapsedMilliseconds < (open ? 3000 : 10000) && !Blocked());
        return null;
    }

    // Allows longer while Claude shows that voice mode is still connecting.
    bool WaitForMic(FocusKeeper focus, bool hidden)
    {
        Stopwatch wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 8000 && !Blocked())
        {
            Thread.Sleep(200);
            if (hidden) GiveBack(focus);
            if (Mic.ClaudeInUse()) return true;
            if (wait.ElapsedMilliseconds > 3000 && Claude.StartButton() != null) return false;
        }
        return false;
    }

    bool Blocked() { return paused || locked || stopping || training || Mic.OtherApp() != null; }

    // True once voice mode is off.
    public bool End()
    {
        List<AutomationElement> all = Claude.Buttons();
        if (Claude.InCall(all)) return false;
        AutomationElement end = Claude.EndIn(all);
        if (end == null && Mic.ClaudeInUse()) end = Claude.MuteIn(all);
        if (end != null) Claude.Press(end);
        for (int i = 0; i < 10; i++)
        {
            Thread.Sleep(300);
            if (!Mic.ClaudeInUse() && Claude.EndButton() == null) return true;
        }
        return false;
    }
}

class HotkeyWindow : NativeWindow
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    readonly Action pressed;
    public readonly bool Ok;
    public HotkeyWindow(Action onPressed)
    {
        pressed = onPressed;
        CreateHandle(new CreateParams());
        Ok = RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.V);   // Ctrl+Alt, no auto-repeat
    }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x0312) pressed(); base.WndProc(ref m); }
    public void Release() { UnregisterHotKey(Handle, 1); DestroyHandle(); }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    static Icon Dot(Color c)
    {
        using (var bmp = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            using (var fill = new SolidBrush(c))
            using (var white = new SolidBrush(Color.White))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(fill, 1, 1, 30, 30);
                g.FillEllipse(white, 12, 6, 8, 13);
                g.FillRectangle(white, 15, 19, 2, 6);
                g.FillRectangle(white, 11, 24, 10, 2);
            }
            IntPtr h = bmp.GetHicon();
            using (Icon tmp = Icon.FromHandle(h)) { var copy = (Icon)tmp.Clone(); return copy; }
        }
    }

    // Read-only report of what the app can see.
    static void Probe()
    {
        Log.Write("Probe: apps on mic = [" + string.Join(", ", Mic.Users()) + "]"
            + "; Claude foreground = " + Claude.IsForeground());
        Claude.Buttons(); Thread.Sleep(1500);   // first query switches on Chromium's accessibility tree
        Log.Write("Probe: buttons = " + Claude.Buttons().Count + "; start = " + (Claude.StartButton() != null) + "; end = " + (Claude.EndButton() != null) + "; mute = " + (Claude.MuteButton() != null) + "; call = " + Claude.InCall(Claude.Buttons()));
        string[] words = { "voice", "micro", "end call", "mute" };
        foreach (string n in Claude.Buttons().Select(b => b.Cached.Name).Where(n => n.Length < 40 && words.Any(w => n.ToLowerInvariant().Contains(w))).Distinct())
            Log.Write("Probe: control visible: " + n);
    }

    // Turns voice mode on, waits, turns it off, and checks the microphone each time.
    static int SelfTest()
    {
        if (Mic.OtherApp() != null) { Log.Write("Test: skipped, " + Mic.OtherApp() + " is using the microphone"); return 2; }
        if (Mic.ClaudeInUse() || Claude.EndButton() != null || Claude.InCall(Claude.Buttons())) { Log.Write("Test: skipped, you are already talking to Claude"); return 2; }
        var keeper = new Keeper();
        bool on = keeper.Engage();
        Log.Write("Test: voice on = " + on + "; Claude on mic = " + Mic.ClaudeInUse());
        Thread.Sleep(4000);
        string[] words = { "voice", "micro", "stop", "end", "mute" };
        foreach (string n in Claude.Buttons().Select(b => b.Cached.Name).Where(n => n.Length < 40 && words.Any(w => n.ToLowerInvariant().Contains(w))).Distinct())
            Log.Write("Test: control visible: " + n);
        Log.Write("Test: apps on mic during voice = " + string.Join(", ", Mic.Users()));
        Log.Write("Test: end button found = " + (Claude.EndButton() != null));
        bool off = false;
        for (int i = 0; i < 5 && !off; i++) off = keeper.End();
        Log.Write("Test: voice off = " + off + "; Claude on mic = " + Mic.ClaudeInUse());
        return on && off ? 0 : 1;
    }

    static byte[] Speech(string voice, int rate, int pitch, double noise, string text, SpeechAudioFormatInfo format, Random rnd)
    {
        using (var tts = new SpeechSynthesizer())
        {
            var ms = new MemoryStream();
            tts.SetOutputToAudioStream(ms, format);
            tts.SelectVoice(voice);
            tts.Rate = rate;
            tts.SpeakSsml("<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'><break time='700ms'/><prosody pitch='"
                + pitch.ToString("+0;-0") + "%'>" + System.Security.SecurityElement.Escape(text) + "</prosody><break time='1200ms'/></speak>");
            byte[] b = ms.ToArray();
            for (int i = 0; i + 1 < b.Length; i += 2)
            {
                int x = BitConverter.ToInt16(b, i) / 2 + (int)((rnd.NextDouble() * 2 - 1) * noise);
                b[i] = (byte)x;
                b[i + 1] = (byte)(x >> 8);
            }
            return b;
        }
    }

    // Trains on one synthetic speaker, then checks other takes from that speaker. Uses no microphone.
    static int TrainTest()
    {
        var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
        var rnd = new Random(7);
        int bad = 0;
        string[] unseen = { "hey", "Claude", "hey Claudia", "hey Carl", "hey Siri", "hey Paul", "hey guys how is it going", "I closed it",
            "play loud music", "we should close it out", "okay so the package should be here by the afternoon", "hey Todd are you there",
            "hey cloudy day", "the weather looks cold", "a lot of it", "hey what did he say", "hello", "yeah okay", "that's fine", "hey clown" };
        using (SpeechRecognitionEngine e = Wake.Create())
        {
            RecognizedAudio last = null;
            e.SpeechRecognized += delegate(object o, SpeechRecognizedEventArgs a) { if (last == null) last = a.Result.Audio; };
            e.SpeechRecognitionRejected += delegate(object o, SpeechRecognitionRejectedEventArgs a) { if (last == null) last = a.Result.Audio; };
            Func<string, string, int, int, double, float[][]> say = (voice, text, rate, pitch, noise) =>
            {
                last = null;
                e.SetInputToAudioStream(new MemoryStream(Speech(voice, rate, pitch, noise, text, format, rnd)), format);
                for (int i = 0; i < 4 && last == null; i++)
                    try { e.Recognize(TimeSpan.FromSeconds(5)); } catch (InvalidOperationException) { break; }
                return VoicePrint.Features(last);
            };
            string[] voices = { "Microsoft David Desktop", "Microsoft Zira Desktop" };
            foreach (bool end in new[] { false, true })
            foreach (string voice in voices)
            {
                string phrase = end ? "goodbye Claude" : "hey Claude";
                string[] ignore = end ? unseen.Concat(new[] { "hey Claude", "good night", "goodbye", "goodbye Todd", "good call", "could Claude do it", "by the way Claude" }).ToArray() : unseen;
                var wake = new List<float[][]>();
                var other = new List<float[][]>();
                int[] rates = { 1, 2, 3, 4, 2, 3, 1, 4 }, pitches = { 0, 6, -6, 0, -8, 8, 4, -4 };
                for (int i = 0; i < TrainForm.Takes; i++) wake.Add(say(voice, phrase, rates[i], pitches[i], 60 + 40 * i));
                foreach (string t in end ? TrainForm.NotEnd : TrainForm.NotWake) other.Add(say(voice, t, 2, 0, 150));
                Log.Write("Train test \"" + phrase + "\" " + voice + ": speech captured " + wake.Count(f => f != null) + "/8 and " + other.Count(f => f != null) + "/" + other.Count);
                VoicePrint v = VoicePrint.Train(wake.Where(f => f != null).ToList(), other.Where(f => f != null).ToList(), end);
                Log.Write("Train test: kept " + v.Kept + ", heard " + v.Heard + ", confused " + v.Confused + ", cutoff " + v.Threshold.ToString("0.000"));
                Action<string, string[], int[], bool, string> check = (label, texts, speeds, want, who) =>
                {
                    int ok = 0, total = 0;
                    string wrong = "";
                    foreach (string t in texts)
                        foreach (int rate in speeds)
                            foreach (int pitch in new[] { -5, 5 })
                            {
                                float[][] f = say(who, t, rate, pitch, 250);
                                total++;
                                if (v.Matches(f) == want) ok++; else wrong += " | " + t + " r" + rate + " " + (f == null ? "none" : v.Score(f).ToString("0.000"));
                            }
                    if (who == voice) bad += total - ok;
                    Log.Write("Train test: " + label + " " + ok + "/" + total + wrong);
                };
                check("own phrase", new[] { phrase }, new[] { 0, 1, 2, 3, 4, 5 }, true, voice);
                if (!end) check("own phrase plus request", new[] { "hey Claude what's the weather today", "hey Claude can you check my calendar" }, new[] { 1, 3 }, true, voice);
                check("other speech ignored", ignore, new[] { 1, 3 }, false, voice);
                check("another speaker's phrase not matched", new[] { phrase }, new[] { 1, 3 }, false, voices.First(x => x != voice));
            }
        }
        return bad == 0 ? 0 : 1;
    }

    // Plays synthesized phrases straight into the recognizer. Uses no microphone or speakers.
    static int WakeTest()
    {
        var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
        string[] yes = { "hey Claude", "Hey, Claude!", "hey Claude what's the weather today", "hey Claude can you check my calendar" };
        string[] bye = { "goodbye Claude", "stop listening Claude" };
        string[] no = { "hey", "Claude", "hey Claudia", "hey Clyde", "hey Carl", "hey Google", "hey cloudy day", "hey Paul", "hey clown",
            "I asked Claude about it yesterday", "Claude told me that already", "hey guys how is it going", "they closed the store early",
            "hey could you pass the salt", "the clouds are out today", "hey Todd are you there", "we should close it out",
            "okay so the package should be here by the afternoon", "hey what did Claude say", "play loud music",
            "The weather this weekend looks cold with snow showers near the lake" };
        int bad = 0;
        using (SpeechRecognitionEngine e = Wake.Create())
        using (var tts = new SpeechSynthesizer())
            foreach (var set in new[] { Tuple.Create("wake", yes), Tuple.Create("end", bye), Tuple.Create("", no) })
            {
                int ok = 0, total = 0;
                var misses = new List<string>();
                foreach (string text in set.Item2)
                    foreach (InstalledVoice v in tts.GetInstalledVoices())
                        foreach (int rate in new[] { -2, 0, 2 })
                        {
                            tts.SelectVoice(v.VoiceInfo.Name);
                            tts.Rate = rate;
                            var audio = new MemoryStream();
                            tts.SetOutputToAudioStream(audio, format);
                            var p = new PromptBuilder();
                            p.AppendBreak(TimeSpan.FromMilliseconds(700));
                            p.AppendText(text);
                            p.AppendBreak(TimeSpan.FromMilliseconds(1200));
                            tts.Speak(p);
                            tts.SetOutputToNull();
                            e.SetInputToAudioStream(new MemoryStream(audio.ToArray()), format);
                            string got = "", detail = "nothing";
                            try
                            {
                                RecognitionResult q;
                                while ((q = e.Recognize(TimeSpan.FromSeconds(5))) != null)
                                {
                                    detail = q.Text + " " + q.Confidence.ToString("0.00");
                                    if (Wake.Sure(q)) { got = q.Grammar.Name; break; }
                                }
                            }
                            catch (InvalidOperationException) { }   // end of the audio
                            total++;
                            if (got == set.Item1) ok++; else misses.Add(text + " [" + rate + "] -> " + detail);
                        }
                bad += total - ok;
                Log.Write("Wake test: " + (set.Item1 == "" ? "correctly ignored" : set.Item1 + " heard") + " " + ok + "/" + total);
                foreach (string m in misses) Log.Write("Wake test:   wrong: " + m);
            }
        return bad == 0 ? 0 : 1;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--probe")) { Probe(); return 0; }
        if (args.Contains("--waketest")) return WakeTest();
        if (args.Contains("--traintest")) return TrainTest();
        if (args.Contains("--trainui")) { Application.EnableVisualStyles(); Application.Run(new TrainForm("Goodbye Claude", TrainForm.NotEnd, VoicePrint.EndFile)); return 0; }
        if (args.Contains("--selftest")) return SelfTest();

        bool first;
        using (var mutex = new Mutex(true, "AlwaysVoiceForClaude", out first))
        {
            if (!first) return 1;
            Application.EnableVisualStyles();
            var keeper = new Keeper();
            Icon green = Dot(Color.FromArgb(34, 160, 80)), grey = Dot(Color.FromArgb(120, 120, 120)), blue = Dot(Color.FromArgb(40, 110, 210)), amber = Dot(Color.FromArgb(214, 137, 16));
            var tray = new NotifyIcon { Icon = amber, Text = "Always Voice: starting", Visible = true };
            var menu = new ContextMenuStrip();
            var status = new ToolStripMenuItem("Starting") { Enabled = false };
            var toggle = new ToolStripMenuItem("Pause listening") { ShortcutKeyDisplayString = "Ctrl+Alt+V" };
            menu.Items.Add(status);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(toggle);
            TrainForm trainer = null;
            Action<string, string[], string> train = (phrase, others, file) =>
            {
                if (trainer != null) { trainer.Activate(); return; }
                if (Mic.ClaudeInUse()) { MessageBox.Show("End your voice chat with Claude first, so it doesn't hear the training.", "Always Voice"); return; }
                keeper.Training = true;
                trainer = new TrainForm(phrase, others, file);
                trainer.FormClosed += delegate { trainer = null; keeper.Training = false; };
                trainer.Show();
                trainer.Activate();
            };
            menu.Items.Add("Train \"Hey Claude\"...", null, delegate { train("Hey Claude", TrainForm.NotWake, VoicePrint.WakeFile); });
            menu.Items.Add("Train \"Goodbye Claude\"...", null, delegate { train("Goodbye Claude", TrainForm.NotEnd, VoicePrint.EndFile); });
            var button = new DesktopButton(keeper.Click, menu);
            var showButton = new ToolStripMenuItem("Desktop button") { Checked = button.Wanted };
            showButton.Click += delegate { button.Toggle(); showButton.Checked = button.Wanted; };
            menu.Items.Add(showButton);
            var opacity = new ToolStripMenuItem("Button opacity");
            foreach (int choice in DesktopButton.Opacities)
            {
                int percent = choice;
                var item = new ToolStripMenuItem(percent + "%") { Checked = percent == button.Resting };
                item.Click += delegate
                {
                    button.SetResting(percent);
                    foreach (ToolStripMenuItem other in opacity.DropDownItems) other.Checked = other == item;
                };
                opacity.DropDownItems.Add(item);
            }
            menu.Items.Add(opacity);
            menu.Opening += delegate { toggle.Text = keeper.Paused ? "Resume listening" : "Pause listening"; };
            menu.Items.Add("Open log", null, delegate { if (File.Exists(Log.File)) Process.Start("notepad.exe", "\"" + Log.File + "\""); });
            menu.Items.Add("Exit", null, delegate { Application.Exit(); });
            tray.ContextMenuStrip = menu;
            IntPtr force = menu.Handle;   // create the handle so BeginInvoke works

            Action flip = delegate
            {
                keeper.Paused = !keeper.Paused;
                toggle.Text = keeper.Paused ? "Resume listening" : "Pause listening";
                tray.ShowBalloonTip(1500, "Always Voice", keeper.Paused ? "Paused" : "Resuming", ToolTipIcon.None);
            };
            toggle.Click += delegate { flip(); };
            tray.DoubleClick += delegate { flip(); };
            var hotkey = new HotkeyWindow(flip);
            if (!hotkey.Ok) { toggle.ShortcutKeyDisplayString = ""; Log.Write("Ctrl+Alt+V is taken by another app; use the tray icon"); }

            keeper.Changed += delegate(State s, string text)
            {
                menu.BeginInvoke((Action)delegate
                {
                    status.Text = text;
                    string tip = "Always Voice: " + text;
                    tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                    button.SetStatus(s == State.Listening ? Color.FromArgb(34, 160, 80) : s == State.Paused ? Color.FromArgb(120, 120, 120)
                        : s == State.Waiting ? Color.FromArgb(40, 110, 210) : Color.FromArgb(214, 137, 16), s == State.Listening);
                    tray.Icon = s == State.Listening ? green : s == State.Paused ? grey : s == State.Waiting ? blue : amber;
                });
            };
            SystemEvents.SessionSwitch += delegate(object o, SessionSwitchEventArgs e)
            {
                if (e.Reason == SessionSwitchReason.SessionLock) keeper.Locked = true;
                if (e.Reason == SessionSwitchReason.SessionUnlock) keeper.Locked = false;
            };

            if (args.Contains("--paused")) { keeper.Paused = true; toggle.Text = "Resume listening"; }
            var worker = new Thread(keeper.Run) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            if (button.Wanted) button.Show();
            Application.Run();

            keeper.Stop();
            worker.Join(8000);   // turns voice mode off if this app turned it on
            button.Dispose();
            hotkey.Release();
            tray.Visible = false;
            tray.Dispose();
            return 0;
        }
    }
}
