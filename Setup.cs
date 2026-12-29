// The one-file installer. Carries the app, the Vosk recognizer and the speech model inside it, so it downloads nothing.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

class Setup : Form
{
    readonly Label title = new Label(), note = new Label();
    readonly ProgressBar bar = new ProgressBar { Visible = false };
    readonly Button main = new Button { Text = "Install" };
    bool done;

    Setup()
    {
        Text = "Install Always Voice";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.White;
        ClientSize = new Size(480, 250);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        title.SetBounds(24, 20, 432, 40);
        title.Font = new Font("Segoe UI Semibold", 17);
        note.SetBounds(24, 66, 432, 100);
        note.ForeColor = Color.FromArgb(80, 80, 80);
        bar.SetBounds(24, 172, 432, 8);
        main.SetBounds(336, 198, 120, 36);
        main.Click += delegate { if (done) Close(); else Begin(); };
        Controls.AddRange(new Control[] { title, note, bar, main });
        AcceptButton = main;
        title.Text = "Say \"Hey Claude\" to start talking";
        note.Text = "Always Voice listens to your microphone while it's running and starts when you sign in. Your speech is matched on this PC and never saved or sent.\n\nNeeds the Claude desktop app.";
    }

    void Begin()
    {
        main.Enabled = false;
        bar.Visible = true;
        title.Text = "Installing...";
        new Thread(delegate()
        {
            string problem = null;
            try { Install(p => BeginInvoke((Action)delegate { bar.Value = p; })); }
            catch (Exception ex) { problem = ex.Message; }
            BeginInvoke((Action)delegate
            {
                main.Enabled = true;
                bar.Visible = false;
                done = problem == null;
                title.Text = done ? "Always Voice is running" : "That didn't work";
                note.Text = done ? "Say \"Hey Claude\", or click the faint button near the bottom right of your desktop.\n\nTo pause it or change settings, right-click its icon near the clock."
                                 : problem + "\n\nYou can try again.";
                main.Text = done ? "Done" : "Try again";
            });
        }) { IsBackground = true }.Start();
    }

    static void Install(Action<int> progress)
    {
        Installed.StopApp();
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload")))
        {
            long total = zip.Entries.Sum(e => e.Length), written = 0;
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string path = Path.Combine(Installed.Dir, e.FullName.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (e.Name != "") e.ExtractToFile(path, true);
                written += e.Length;
                progress((int)(100 * written / total));
            }
        }
        Installed.Register();
        Process.Start(new ProcessStartInfo(Installed.Exe) { WorkingDirectory = Installed.Dir });
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--quiet")) { Install(delegate { }); return 0; }
        Application.EnableVisualStyles();
        Application.Run(new Setup());
        return 0;
    }
}
