// AlwaysVoice: say "Hey Claude" to start voice mode in the Claude desktop app.
// The wake phrase is matched on this PC by the Vosk recognizer; audio is never saved or sent.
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
using System.Speech.Synthesis;
using System.Text;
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
    delegate bool EnumWindow(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int max);

    public const string CodeStart = "Talk to Claude";   // the voice button in Code sessions
    static readonly string[] StartNames = { "Use voice mode", CodeStart };
    static readonly string[] EndNames = { "End voice mode" };
    static readonly string[] CallNames = { "End call" };   // shown only for calls in Code sessions; pressed only when the user clicks the desktop button or the wake phrase was misheard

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

    // Claude's windows, front to back. UI Automation would ask every app on the PC, so a frozen or closing one could break this.
    static List<IntPtr> Windows()
    {
        HashSet<int> pids = Pids();
        var found = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pids.Contains((int)pid) && IsWindowVisible(h)) found.Add(h);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // Claude's open window, minimized or not. Zero when it is closed.
    public static IntPtr Handle()
    {
        return Windows().FirstOrDefault(delegate(IntPtr h)
        {
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            return name.ToString() == "Chrome_WidgetWin_1";
        });
    }
    public static bool IsOpen() { return Handle() != IntPtr.Zero; }

    // True if the open screen has somewhere to type, so replacing it could lose the user's place.
    public static bool ShowsTextBox()
    {
        IntPtr h = Handle();
        try { return h != IntPtr.Zero && AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)) != null; }
        catch (ElementNotAvailableException) { return true; }
    }

    // Shows Claude's window as it is, without changing what is open in it.
    public static void BringForward()
    {
        IntPtr h = Handle();
        if (h == IntPtr.Zero) return;
        if (IsIconic(h)) ShowWindow(h, 9);
        uint pid, front = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
        AttachThreadInput(me, front, true);
        SetForegroundWindow(h);
        AttachThreadInput(me, front, false);
    }

    public static List<AutomationElement> Buttons()
    {
        var found = new List<AutomationElement>();
        var isButton = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        foreach (IntPtr h in Windows())
        {
            try
            {
                var cache = new CacheRequest();
                cache.Add(AutomationElement.NameProperty);
                cache.Add(AutomationElement.IsEnabledProperty);
                using (cache.Activate())
                    foreach (AutomationElement b in AutomationElement.FromHandle(h).FindAll(TreeScope.Descendants, isButton)) found.Add(b);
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
// Picks the app's phrases out of what the listener hears.
class Spotter
{
    string before;
    int ticks;
    public bool Said { get; private set; }   // the phrase in this stretch of speech was already reported

    // "wake", "end" or null.
    static string Phrase(string[] w, double[] sure)
    {
        for (int i = 0; i + 1 < w.Length; i++)
        {
            Func<int, string, bool> at = (k, word) => k < w.Length && w[k] == word && (sure == null || sure[k] >= 0.5);
            // "Hey Claude, can you..." runs together into "hey claudia" plus more words.
            if (at(i, "hey") && (at(i + 1, "claude") || at(i + 1, "claudia") && i + 2 < w.Length)) return "wake";
            if (at(i, "goodbye") && at(i + 1, "claude") || at(i, "stop") && at(i + 1, "listening") && at(i + 2, "claude")) return "end";
        }
        return null;
    }

    static readonly string[] Cheers = { "dance", "happy new year", "merry christmas", "happy halloween", "happy birthday", "congratulations",
        "awesome", "good job", "great job", "nice work", "well done" };

    // The first phrase worth dancing to, or null.
    public static string Cheer(Utterance u)
    {
        return Cheers.FirstOrDefault(c =>
        {
            string[] w = c.Split(' ');
            return Enumerable.Range(0, u.Words.Length).Any(i => u.Words.Skip(i).Take(w.Length).SequenceEqual(w) && u.Sure.Skip(i).Take(w.Length).All(s => s >= 0.7));
        });
    }

    // Reports a phrase once it has held for 0.2 seconds, so talk or a TV in the background can't delay it.
    public string Hearing(string[] words)
    {
        string now = Phrase(words, null);
        ticks = now == before ? ticks + 1 : 1;
        before = now;
        if (now == null) Said = false;
        if (now == null || ticks < 2 || Said) return null;
        Said = true;
        return now;
    }

    public string Heard(Utterance u)
    {
        string now = Said ? null : Phrase(u.Words, u.Sure);
        before = null;
        Said = false;
        return now;
    }
}

class Wake
{
    Listener listener;
    volatile bool woke, ended;
    long lastSpeech = DateTime.UtcNow.Ticks;
    readonly AutoResetEvent signal;

    public event Action<string> Cheered;

    public Wake(AutoResetEvent s) { signal = s; }
    public DateTime LastSpeech { get { return new DateTime(Interlocked.Read(ref lastSpeech), DateTimeKind.Utc); } }
    public bool TakeWake() { bool w = woke; woke = false; return w; }
    public bool TakeEnd() { bool e = ended; ended = false; return e; }

    // Keeps the recognizer running on the default microphone. False if there is no usable one.
    public bool Ensure()
    {
        if (listener != null && !listener.Failed) return true;
        Stop();
        var l = new Listener();
        var spotter = new Spotter();
        l.Hearing += delegate(string[] words)
        {
            if (words.Contains("[unk]")) Interlocked.Exchange(ref lastSpeech, DateTime.UtcNow.Ticks);   // plain noise comes out as "hey"
            Report(spotter.Hearing(words));
        };
        l.Heard += delegate(Utterance u)
        {
            Report(spotter.Heard(u));
            string cheer = Spotter.Cheer(u);
            if (cheer != null && Cheered != null) Cheered(cheer);
        };
        if (!l.Start()) { l.Dispose(); return false; }
        listener = l;
        return true;
    }

    void Report(string phrase)
    {
        if (phrase == null) return;
        Log.Write(phrase == "wake" ? "Heard \"Hey Claude\"" : "Heard goodbye");
        if (phrase == "wake") woke = true; else ended = true;
        signal.Set();
    }

    public void Stop()
    {
        if (listener == null) return;
        listener.Dispose();
        listener = null;
        woke = ended = false;
    }
}

enum State { Starting, Listening, Paused, Waiting, Retrying }

class Keeper
{
    static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);
    static readonly TimeSpan Unanswered = TimeSpan.FromSeconds(120);
    const string Ready = "Say \"Hey Claude\"";

    public event Action<State, string> Changed;
    public event Action Woke;             // about to turn voice mode on
    public event Action<bool> Answered;   // whether it came on
    public event Action<bool> Talking;    // you or Claude started or stopped speaking on a call
    public event Action<string> Cheered;  // a phrase worth dancing to
    readonly ManualResetEvent call = new ManualResetEvent(false);
    readonly AutoResetEvent signal = new AutoResetEvent(false);
    readonly Wake wake;
    volatile bool paused, locked, stopping, clicked;
    volatile bool rest;   // started from the button while paused, so pause again afterwards
    bool engaged;   // a voice session started by the wake phrase is on
    DateTime? misheard;   // when the wake phrase started a Code call in which Claude has not spoken yet
    volatile int spoken;  // how often Claude's voice was heard, checked five times a second
    int gone, ticks;
    string ending;   // why voice is being turned off; kept until it really is
    DateTime otherSeen = DateTime.MinValue, lastActive;
    string last = "";

    public Keeper()
    {
        wake = new Wake(signal);
        wake.Cheered += delegate(string phrase) { if (Cheered != null) Cheered(phrase); };
    }
    public bool Paused { get { return paused; } set { rest = false; paused = value; signal.Set(); } }
    public void Click() { clicked = true; signal.Set(); }
    public bool Locked { set { locked = value; signal.Set(); } }

    void Set(State s, string text)
    {
        if (last == s + text) return;
        last = s + text;
        Log.Write(s + ": " + text);
        if (Changed != null) Changed(s, text);
    }

    // Follows who is speaking, five times a second during a call and not at all otherwise.
    void FollowTalk()
    {
        bool talking = false;
        DateTime heard = DateTime.MinValue;
        while (!stopping)
        {
            bool on = call.WaitOne(talking ? 0 : 1000);
            try
            {
                bool claude = on && Mic.ClaudeSpeaking();
                if (claude) spoken++;
                if (claude || on && DateTime.UtcNow - wake.LastSpeech < TimeSpan.FromSeconds(0.4)) heard = DateTime.UtcNow;
            }
            catch (Exception ex) { LogError(ex); Thread.Sleep(1000); }
            bool now = on && DateTime.UtcNow - heard < TimeSpan.FromSeconds(0.8);   // bridges the gaps between words
            if (now != talking && Talking != null) Talking(now);
            talking = now;
            if (on) Thread.Sleep(200);
        }
    }

    public void Run()
    {
        new Thread(FollowTalk) { IsBackground = true, Name = "Talk" }.Start();
        FocusKeeper.Repair(Claude.Handle());
        while (!stopping)
        {
            try { Tick(); }
            catch (Exception ex) { LogError(ex); }
            signal.WaitOne(1000);
        }
        wake.Stop();
        if (engaged) Finish("Exiting");
    }
    public void Stop() { stopping = true; signal.Set(); }

    static void LogError(Exception ex)
    {
        IEnumerable<string> steps = new StackTrace(ex).GetFrames().Take(6).Select(f => f.GetMethod().DeclaringType.Name + "." + f.GetMethod().Name);
        Log.Write("Error: " + ex.GetType().Name + " 0x" + Marshal.GetHRForException(ex).ToString("X8") + ": " + ex.Message + " in " + string.Join(" < ", steps));
    }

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
                    : other != null ? other + " is using the microphone"
                    : settling ? "Microphone just freed up" : null;
        if (hold != null)
        {
            wake.Stop();
            call.Reset();
            misheard = null;
            if (click) { Log.Write("Ignored the button: " + hold); SystemSounds.Hand.Play(); }
            if (engaged) Finish(hold);
            else Set(State.Paused, hold);
            return;
        }
        if (!wake.Ensure()) { Set(State.Retrying, "No microphone found"); return; }

        bool on = Mic.ClaudeInUse();
        if (on) call.Set(); else call.Reset();
        bool said = wake.TakeWake(), bye = wake.TakeEnd();
        if (click && on && Claude.InCall(Claude.Buttons()))
        {
            engaged = false;
            Log.Write("You clicked the button, ending the call: " + HangUp());
            return;
        }
        if (click && (on || engaged)) { engaged = true; Finish("You clicked the button"); clicked = false; return; }
        if (engaged) { Watch(on, bye); return; }
        if (on)
        {
            if (misheard != null) AwaitAnswer();
            Set(State.Listening, "Claude is listening");
            return;
        }
        misheard = null;
        if (click) Log.Write("Button clicked");
        if (said || click)
        {
            SystemSounds.Asterisk.Play();
            if (Woke != null) Woke();
            bool started = false;
            try { started = Engage(); }
            finally { if (Answered != null) Answered(started); }
            if (started && said && !engaged) misheard = DateTime.UtcNow;
            clicked = false;   // drop clicks made while it was starting
            return;
        }
        Set(State.Waiting, Ready);
    }

    // Hangs up a Code call that the wake phrase started if Claude never speaks, since nobody was talking to it.
    void AwaitAnswer()
    {
        TimeSpan since = DateTime.UtcNow - misheard.Value;
        if (since < TimeSpan.FromSeconds(3)) spoken = 0;   // sounds Claude makes as the call starts
        else if (spoken >= 3) misheard = null;
        else if (since > Unanswered)
        {
            bool done = HangUp();
            Log.Write(done ? "Hung up: Claude said nothing for two minutes, so \"Hey Claude\" was probably misheard" : "Could not hang up an unanswered call, trying again");
            misheard += TimeSpan.FromSeconds(done ? 5 : 30);   // looks again in case the call is still on
        }
    }

    // Ends a Code call without bringing Claude's window to the front.
    bool HangUp()
    {
        lastMove = null;
        FocusKeeper focus = Claude.KeepBehind();
        try
        {
            Raise(focus, false);
            AutomationElement end = Claude.CallEndIn(Claude.Buttons());
            if (end == null)
            {
                Raise(focus, true);
                Thread.Sleep(500);
                end = Claude.CallEndIn(Claude.Buttons());
            }
            bool pressed = end != null && Claude.Press(end);
            HoldBack(focus, 1000);
            return pressed;
        }
        finally { focus.Lower(); }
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
        FocusKeeper focus = Claude.KeepBehind();
        try { return Engage(focus); }
        finally { focus.Lower(); }
    }

    bool Engage(FocusKeeper focus)
    {
        gone = 0;
        ending = null;
        lastActive = DateTime.UtcNow;
        lastMove = null;
        Stopwatch clock = Stopwatch.StartNew();
        string problem = "";
        bool cleared = false;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                if (attempt == 1) Raise(focus, false);
                if (!cleared && OnCall()) { Log.Write("Ignored the wake phrase: you're on a call"); return false; }
                cleared = true;
                if (Blocked()) break;

                // Claude stalls while covered, so it is raised unseen. Only the last attempt shows it.
                bool hidden = attempt < 3;
                if (attempt == 2) Raise(focus, true);
                if (!hidden) focus.Lower();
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
                    engaged = !End(focus);
                }
            }
            catch (COMException ex)   // seen while Claude's window changes just after a call ends
            {
                LogError(ex);
                problem = "Claude's window did not answer";
                Thread.Sleep(300);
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

    // The microphone is free, so a call still on screen is over, muted or closing. Gives it a moment to clear.
    bool OnCall()
    {
        for (int i = 0; i < 6 && Claude.InCall(Claude.Buttons()); i++)
        {
            if (i == 0) Log.Write("A finished or muted call is still on screen, waiting for it to clear");
            Thread.Sleep(500);
            if (Mic.ClaudeInUse()) return true;
        }
        return false;
    }

    void Raise(FocusKeeper focus, bool always)
    {
        IntPtr h = Claude.Handle();
        if (h != IntPtr.Zero && focus.RaiseUnseen(h, always)) Log.Write("Claude's window: woken unseen");
    }

    string lastMove;
    void GiveBack(FocusKeeper focus)
    {
        string did = focus.GiveBack();
        if (did != null && did != lastMove) Log.Write("Claude's window: " + did);
        if (did != null) lastMove = did;
    }

    // Claude may come forward a moment after one of its buttons is pressed, so keep giving focus back for a while.
    void HoldBack(FocusKeeper focus, int ms)
    {
        for (Stopwatch wait = Stopwatch.StartNew(); wait.ElapsedMilliseconds < ms; Thread.Sleep(20)) GiveBack(focus);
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
            try
            {
                if (Mic.ClaudeInUse()) return true;
                if (wait.ElapsedMilliseconds > 3000 && Claude.StartButton() != null) return false;
            }
            catch (COMException ex) { LogError(ex); }
        }
        return false;
    }

    bool Blocked() { return paused || locked || stopping || Mic.OtherApp() != null; }

    // True once voice mode is off. Leaves Claude's window where it was.
    public bool End()
    {
        lastMove = null;
        FocusKeeper focus = Claude.KeepBehind();
        try
        {
            Raise(focus, false);
            bool off = End(focus);
            HoldBack(focus, 500);
            return off;
        }
        finally { focus.Lower(); }
    }

    bool End(FocusKeeper focus)
    {
        List<AutomationElement> all = Claude.Buttons();
        if (Claude.InCall(all)) return false;
        AutomationElement end = Claude.EndIn(all);
        if (end == null && Mic.ClaudeInUse()) end = Claude.MuteIn(all);
        if (end != null) Claude.Press(end);
        for (int i = 0; i < 10; i++)
        {
            HoldBack(focus, 300);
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

    // The button's character for the tray, all in the status color.
    static Icon Sprite(Color status)
    {
        int size = SystemInformation.SmallIconSize.Width;
        Func<int, int> edge = x => x <= 8 ? x * size / 16 : size - (16 - x) * size / 16;   // whole pixels, the same on both sides, so it stays sharp and even at any display scale
        using (var bmp = new Bitmap(size, size))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            using (var fill = new SolidBrush(status))
            using (var black = new SolidBrush(Looks.Colors['k']))
                for (int y = 4; y < 18; y++)
                    for (int x = 1; x < 17; x++)
                    {
                        if (Looks.Plain[y][x] == ' ') continue;
                        g.FillRectangle(Looks.Plain[y][x] == 'k' ? black : fill, edge(x - 1), edge(y - 4), edge(x) - edge(x - 1), edge(y - 3) - edge(y - 4));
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

    static void Play(Listener l, byte[] pcm)
    {
        for (int i = 0; i < pcm.Length; i += 3200) l.Feed(pcm.Skip(i).Take(3200).ToArray(), Math.Min(3200, pcm.Length - i));
        l.Flush();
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
        string got = "", detail = "nothing";
        using (var l = new Listener())
        using (var tts = new SpeechSynthesizer())
        {
            var spotter = new Spotter();
            l.Hearing += delegate(string[] words) { if (got == "") got = spotter.Hearing(words) ?? ""; };
            l.Heard += delegate(Utterance u) { detail = u.ToString(); string name = spotter.Heard(u); if (got == "") got = name ?? ""; };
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
                            got = "";
                            detail = "nothing";
                            Play(l, audio.ToArray());
                            total++;
                            if (got == set.Item1) ok++; else misses.Add(text + " [" + rate + "] -> " + detail);
                        }
                bad += total - ok;
                Log.Write("Wake test: " + (set.Item1 == "" ? "correctly ignored" : set.Item1 + " heard") + " " + ok + "/" + total);
                foreach (string m in misses) Log.Write("Wake test:   wrong: " + m);
            }
        }
        return bad == 0 ? 0 : 1;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--probe")) { Probe(); return 0; }
        if (args.Contains("--waketest")) return WakeTest();
        if (args.Contains("--selftest")) return SelfTest();
        if (args.Contains("--uninstall")) { Application.EnableVisualStyles(); Installed.Uninstall(); return 0; }

        bool first;
        using (var mutex = new Mutex(true, "AlwaysVoiceForClaude", out first))
        {
            if (!first) return 1;
            Application.EnableVisualStyles();
            var keeper = new Keeper();
            Icon green = Sprite(Color.FromArgb(0, 205, 90)), grey = Sprite(Color.FromArgb(120, 120, 120)), blue = Sprite(Color.FromArgb(0, 140, 255)), amber = Sprite(Color.FromArgb(214, 137, 16));
            var tray = new NotifyIcon { Icon = amber, Text = "Always Voice: starting", Visible = true };
            var menu = new ContextMenuStrip();
            var status = new ToolStripMenuItem("Starting") { Enabled = false };
            var toggle = new ToolStripMenuItem("Pause listening") { ShortcutKeyDisplayString = "Ctrl+Alt+V" };
            menu.Items.Add(status);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(toggle);
            var button = new DesktopButton(keeper.Click, menu);
            var showButton = new ToolStripMenuItem("Desktop button") { Checked = button.Wanted };
            showButton.Click += delegate { button.Toggle(); showButton.Checked = button.Wanted; };
            menu.Items.Add(showButton);
            var onTop = new ToolStripMenuItem("Keep button on top") { Checked = button.OnTop };
            onTop.Click += delegate { button.ToggleOnTop(); onTop.Checked = button.OnTop; };
            menu.Items.Add(onTop);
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
            var animations = new ToolStripMenuItem("Animations") { Checked = button.Animated };
            animations.Click += delegate { button.ToggleAnimated(); animations.Checked = button.Animated; };
            menu.Items.Add(animations);
            menu.Opening += delegate { toggle.Text = keeper.Paused ? "Resume listening" : "Pause listening"; };
            menu.Items.Add("Open log", null, delegate { if (File.Exists(Log.File)) Process.Start("notepad.exe", "\"" + Log.File + "\""); });
            menu.Items.Add("Exit", null, delegate { Application.Exit(); });
            tray.ContextMenuStrip = menu;
            IntPtr force = menu.Handle;   // create the handle so BeginInvoke works
            var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Installed.QuitSignal);   // the installer and uninstaller set it
            ThreadPool.RegisterWaitForSingleObject(quit, delegate { menu.BeginInvoke((Action)Application.Exit); }, null, -1, true);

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
                    button.SetStatus(s == State.Listening ? Color.FromArgb(0, 205, 90) : s == State.Paused ? Color.FromArgb(120, 120, 120)
                        : s == State.Waiting ? Color.FromArgb(0, 140, 255) : Color.FromArgb(214, 137, 16), s == State.Listening);
                    tray.Icon = s == State.Listening ? green : s == State.Paused ? grey : s == State.Waiting ? blue : amber;
                });
            };
            keeper.Woke += delegate { menu.BeginInvoke((Action)button.Woke); };
            keeper.Answered += delegate(bool started) { menu.BeginInvoke((Action)delegate { button.Answered(started); }); };
            keeper.Talking += delegate(bool on) { menu.BeginInvoke((Action)delegate { button.Talk(on); }); };
            keeper.Cheered += delegate(string phrase) { menu.BeginInvoke((Action)delegate { button.Cheer(phrase); }); };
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
