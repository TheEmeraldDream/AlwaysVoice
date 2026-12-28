// Where Always Voice lives on this PC, shared by the installer and the app's own uninstaller.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AlwaysVoice")]
[assembly: AssemblyProduct("AlwaysVoice")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Installed
{
    public const string QuitSignal = "AlwaysVoiceForClaudeQuit";
    const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AlwaysVoice";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AlwaysVoice");
    public static readonly string Exe = Path.Combine(Dir, "AlwaysVoice.exe");
    static readonly string[] Links = {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "AlwaysVoice.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AlwaysVoice.lnk") };

    // Asks the running copy to exit, so it can turn voice mode off first.
    public static void StopApp()
    {
        EventWaitHandle quit;
        if (EventWaitHandle.TryOpenExisting(QuitSignal, out quit)) quit.Set();
        int me = Process.GetCurrentProcess().Id;
        foreach (Process p in Process.GetProcessesByName("AlwaysVoice"))
        {
            if (p.Id == me || !string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
            if (quit == null || !p.WaitForExit(12000)) { p.Kill(); p.WaitForExit(); }
        }
    }

    public static void Register()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        foreach (string path in Links)
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = Exe;
            link.WorkingDirectory = Dir;
            link.Description = "Say \"Hey Claude\" to start voice mode";
            link.Save();
        }
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Entry))
        {
            k.SetValue("DisplayName", "AlwaysVoice");
            k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            k.SetValue("Publisher", "TheEmeraldDream");
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
    }

    public static void Uninstall()
    {
        if (!string.Equals(Application.ExecutablePath, Exe, StringComparison.OrdinalIgnoreCase)) { MessageBox.Show("This copy of Always Voice isn't installed.", "Always Voice"); return; }
        DialogResult keep = MessageBox.Show("Always Voice will be removed.\n\nKeep your voice training and button settings in case you install it again?", "Uninstall Always Voice", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (keep == DialogResult.Cancel) return;
        StopApp();
        foreach (string path in Links) File.Delete(path);
        Registry.CurrentUser.DeleteSubKey(Entry, false);
        foreach (string folder in new[] { "engine", "model" })
            if (Directory.Exists(Path.Combine(Dir, folder))) Directory.Delete(Path.Combine(Dir, folder), true);
        foreach (string name in new[] { "LICENSE", "THIRD-PARTY.txt", "AlwaysVoice.log" }) File.Delete(Path.Combine(Dir, name));
        if (keep == DialogResult.No)
            foreach (string name in new[] { "voiceprint.dat", "voiceprint-goodbye.dat", "button.txt", "ignore.txt" }) File.Delete(Path.Combine(Dir, name));
        MessageBox.Show("Always Voice has been removed.", "Always Voice");
        // This program can't delete itself while it runs. The folder goes too if nothing is left in it.
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Exe + "\" & rd \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }
}
