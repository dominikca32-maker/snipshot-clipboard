// Addon fuer Snipshot: Verlauf der Zwischenablage mit Suche und festen Textbausteinen.
// Vorgabe Win+V, solange das Addon laeuft, statt des Verlaufs von Windows; im Tray-Menue und in der Einrichtung aenderbar.
// Der Verlauf liegt verschluesselt (Windows-Anmeldung) in Addons\Clipboard, die Textbausteine als lesbare Snippets.txt.
// Was Passwortmanager als geheim kennzeichnen, wird nicht aufgenommen.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Windows-DLLs nur aus System32, nie aus dem Ordner der exe: dort koennte jemand eine gleichnamige ablegen
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

static class Win
{
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint f);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] public static extern UIntPtr GlobalSize(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string text);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    // Rohe Bytes eines Formats; die Zwischenablage muss offen sein. null: nicht da oder zu gross
    public static byte[] Raw(uint f, int max)
    {
        if (!IsClipboardFormatAvailable(f)) return null;
        IntPtr h = GetClipboardData(f);
        if (h == IntPtr.Zero) return null;
        long n = (long)GlobalSize(h).ToUInt64();
        if (n <= 0 || n > max) return null;
        IntPtr p = GlobalLock(h);
        if (p == IntPtr.Zero) return null;
        try
        {
            byte[] b = new byte[n];
            Marshal.Copy(p, b, 0, b.Length);
            return b;
        }
        finally { GlobalUnlock(h); }
    }

    // Strg+V in das Fenster vorn. Noch gedrueckte Umschalttasten vorher loesen, sonst kommt etwas anderes an.
    public static void SendPaste()
    {
        keybd_event(0xE8, 0, 0, UIntPtr.Zero);      // unbelegt: Alt oder Win allein wuerden ein Menue oeffnen
        keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        foreach (int vk in new int[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
            if (GetAsyncKeyState(vk) < 0) keybd_event((byte)vk, 0, (uint)(vk == 0xA3 || vk == 0xA5 || vk >= 0x5B && vk <= 0x5C ? 3 : 2), UIntPtr.Zero);
        keybd_event(0x11, 0x1D, 0, UIntPtr.Zero);
        keybd_event(0x56, 0x2F, 0, UIntPtr.Zero);
        keybd_event(0x56, 0x2F, 2, UIntPtr.Zero);
        keybd_event(0x11, 0x1D, 2, UIntPtr.Zero);
    }
}

sealed class Entry
{
    public const int Txt = 0, Img = 1, Files = 2;
    public int Kind;
    public string Text;              // Text; Bild: Pruefsumme und zugleich Dateiname; Dateien: ein Pfad je Zeile
    public byte[] Html, Rtf;         // Formatierung, wenn es eine gab
    public int W, H;
    public DateTime Time;
    public Bitmap Thumb;             // nur solange das Fenster offen ist
    public bool Asked;

    public bool Same(Entry o) { return o.Kind == Kind && o.Text == Text; }
}

sealed class Snippet { public string Title = "", Text = ""; }

public sealed class ClipboardAddon : Addon
{
    const int MaxEntries = 300, MaxImages = 60, MaxText = 4000000, MaxFormat = 400000;

    // Unsichtbares Fenster, dem Windows jede Aenderung der Zwischenablage meldet
    sealed class Listener : NativeWindow
    {
        public Action Hit;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x031D && Hit != null) Hit();
            base.WndProc(ref m);
        }
    }

    internal AddonHost Host;
    internal readonly List<Entry> Items = new List<Entry>();           // neueste zuerst
    internal readonly List<Snippet> Snippets = new List<Snippet>();
    internal ClipForm Form;
    readonly Listener listener = new Listener();
    readonly System.Windows.Forms.Timer readTimer = new System.Windows.Forms.Timer(), saveTimer = new System.Windows.Forms.Timer(), pasteTimer = new System.Windows.Forms.Timer();
    readonly object disk = new object();
    uint ownSeq, fHtml, fRtf, fPng, fSecret, fIgnore, fAllowed;
    int tries, pasteTries, saveNo, savedNo;
    IntPtr pasteTo;
    bool stopped, snippetsUnread;       // unread: Datei war da, aber nicht lesbar - dann nicht ueberschreiben

    public override int Api { get { return AddonHost.Version; } }
    public override string Name { get { return T("Zwischenablage", "Clipboard", "Portapapeles"); } }

    internal string T(string de, string en, string es) { return Host == null || Host.Lang == 1 ? en : (Host.Lang == 0 ? de : es); }

    string HistoryFile { get { return Path.Combine(Host.Folder, "History.dat"); } }
    string SnippetFile { get { return Path.Combine(Host.Folder, "Snippets.txt"); } }
    string ImageFile(string id) { return Path.Combine(Host.Folder, id + ".img"); }
    internal bool Paused { get { return Host.Get("Paused", "0") == "1"; } }

    public override void Start(AddonHost host)
    {
        Host = host;
        Directory.CreateDirectory(host.Folder);
        LoadHistory();
        LoadSnippets();
        fHtml = Win.RegisterClipboardFormat("HTML Format");
        fRtf = Win.RegisterClipboardFormat("Rich Text Format");
        fPng = Win.RegisterClipboardFormat("PNG");
        fSecret = Win.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        fIgnore = Win.RegisterClipboardFormat("Clipboard Viewer Ignore");
        fAllowed = Win.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        readTimer.Tick += delegate { readTimer.Stop(); Read(); };
        saveTimer.Interval = 2000;
        saveTimer.Tick += delegate { saveTimer.Stop(); SaveHistory(false); };
        pasteTimer.Interval = 40;
        pasteTimer.Tick += delegate { PasteTick(); };
        listener.Hit = delegate { tries = 0; Wait(120); };
        listener.CreateHandle(new CreateParams());
        Win.AddClipboardFormatListener(listener.Handle);
        host.SetKey("Win+V", Toggle);
    }

    public override void Stop()
    {
        if (stopped) return;
        stopped = true;
        if (Form != null) Form.Close();
        readTimer.Dispose();
        pasteTimer.Dispose();
        bool open = saveTimer.Enabled;
        saveTimer.Dispose();
        if (listener.Handle != IntPtr.Zero)
        {
            Win.RemoveClipboardFormatListener(listener.Handle);
            listener.DestroyHandle();
        }
        if (open) SaveHistory(true);
        lock (disk) { }                // ein laufendes Speichern zu Ende bringen
    }

    public override void LangChanged() { if (Form != null) Form.Close(); }

    public override void Menu(ToolStripItemCollection items)
    {
        items.Add(T("Öffnen", "Open", "Abrir") + " (" + Host.KeyName + ")", null, delegate { if (Form == null) Toggle(); });
        ToolStripMenuItem pause = new ToolStripMenuItem(T("Nichts mitschreiben", "Pause recording", "Pausar el registro"));
        pause.Checked = Paused;
        pause.Click += delegate { Host.Set("Paused", Paused ? "0" : "1"); };
        items.Add(pause);
        items.Add(T("Taste ändern …", "Change key …", "Cambiar tecla …"), null, delegate { Host.ChangeKey(); });
        items.Add(T("Verlauf leeren …", "Clear history …", "Vaciar historial …"), null, delegate { Clear(); });
    }

    void Clear()
    {
        if (MessageBox.Show(T("Den ganzen Verlauf der Zwischenablage löschen? Textbausteine bleiben.", "Delete the whole clipboard history? Snippets stay.", "¿Borrar todo el historial del portapapeles? Los fragmentos se conservan."),
            "Snipshot", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        if (Form != null) Form.Close();
        while (Items.Count > 0) Remove(Items[0]);
        saveTimer.Stop();
        SaveHistory(false);
    }

    void Toggle()
    {
        if (Form != null) { if (!Form.Busy) Form.Close(); return; }
        IntPtr before = Win.GetForegroundWindow();
        ClipForm f = Form = new ClipForm(this, before);
        f.FormClosed += delegate
        {
            Form = null;
            foreach (Entry e in Items)
            {
                if (e.Thumb != null) { e.Thumb.Dispose(); e.Thumb = null; }
                e.Asked = false;
            }
            f.BeginInvoke((MethodInvoker)f.Dispose);
            Host.Trim();
        };
        f.Show();
        f.Activate();
        Win.SetForegroundWindow(f.Handle);
    }

    // ---- Mitschreiben ----
    void Wait(int ms) { readTimer.Stop(); readTimer.Interval = ms; readTimer.Start(); }

    void Read()
    {
        uint seq = Win.GetClipboardSequenceNumber();
        if (stopped || Paused || seq == ownSeq) return;
        if (Win.IsClipboardFormatAvailable(fSecret) || Win.IsClipboardFormatAvailable(fIgnore)) return;
        Entry e = new Entry();
        byte[] png = null;
        if (!Win.OpenClipboard(listener.Handle)) { if (++tries < 8) Wait(150); return; }
        try
        {
            byte[] ok = Win.Raw(fAllowed, 64);
            if (ok != null && ok.Length >= 4 && BitConverter.ToInt32(ok, 0) == 0) return;
            byte[] t = Win.Raw(13, MaxText * 2);
            if (t != null)
            {
                string s = Encoding.Unicode.GetString(t);
                int end = s.IndexOf('\0');
                if (end >= 0) s = s.Substring(0, end);
                if (s.Trim().Length > 0)
                {
                    e.Text = s;
                    e.Html = Win.Raw(fHtml, MaxFormat);
                    e.Rtf = Win.Raw(fRtf, MaxFormat);
                }
            }
            if (e.Text == null) png = Win.Raw(fPng, 60000000);
        }
        finally { Win.CloseClipboard(); }
        if (e.Text != null) { Add(e); return; }
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                StringCollection c = Clipboard.GetFileDropList();
                if (c.Count == 0) return;
                string[] all = new string[c.Count];
                c.CopyTo(all, 0);
                e.Kind = Entry.Files;
                e.Text = string.Join("\n", all);
                Add(e);
                return;
            }
            Image img = null;
            if (png == null)
            {
                if (!Clipboard.ContainsImage()) return;
                img = Clipboard.GetImage();
                if (img == null) return;
            }
            // Packen, Pruefsumme und Speichern dauern bei grossen Bildern: nicht auf dem UI-Thread
            ThreadPool.QueueUserWorkItem(delegate { TakeImage(e, img, png); });
        }
        catch (ExternalException) { if (++tries < 8) Wait(150); }
        catch { }
    }

    void TakeImage(Entry e, Image img, byte[] png)
    {
        try
        {
            if (png == null) using (img) using (MemoryStream m = new MemoryStream())
            {
                img.Save(m, ImageFormat.Png);
                png = m.ToArray();
                e.W = img.Width;
                e.H = img.Height;
            }
            else using (MemoryStream m = new MemoryStream(png)) using (Image i = Image.FromStream(m, false, false)) { e.W = i.Width; e.H = i.Height; }
            using (SHA1 sha = SHA1.Create()) e.Text = BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "").ToLowerInvariant();
            e.Kind = Entry.Img;
            string path = ImageFile(e.Text);
            if (!File.Exists(path)) File.WriteAllBytes(path, Lock(png));
            Host.Post(delegate { if (!stopped) Add(e); });
        }
        catch { }
    }

    internal void Add(Entry e)
    {
        e.Time = DateTime.Now;
        int at = Items.FindIndex(e.Same);
        if (at >= 0) Items.RemoveAt(at);          // schon da: nach oben, mit der neuen Formatierung
        Items.Insert(0, e);
        int images = 0;
        for (int i = 0; i < Items.Count; i++)
            if ((Items[i].Kind == Entry.Img && ++images > MaxImages) || i >= MaxEntries) Remove(Items[i--]);
        SaveSoon();
        if (Form != null) Form.Reload();
    }

    internal void Remove(Entry e)
    {
        Items.Remove(e);
        if (e.Thumb != null) { e.Thumb.Dispose(); e.Thumb = null; }
        if (e.Kind == Entry.Img) try { File.Delete(ImageFile(e.Text)); } catch { }
        SaveSoon();
    }

    // ---- Einfuegen ----
    static bool Exists(string p) { return File.Exists(p) || Directory.Exists(p); }

    // Legt den Eintrag in die Zwischenablage; false: geht nicht (mehr)
    internal bool Put(Entry e, bool plain)
    {
        DataObject d = new DataObject();
        Image img = null;
        try
        {
            if (e.Kind == Entry.Txt)
            {
                d.SetData(DataFormats.UnicodeText, e.Text);
                if (!plain && e.Html != null) d.SetData(DataFormats.Html, new MemoryStream(e.Html));
                if (!plain && e.Rtf != null) d.SetData(DataFormats.Rtf, new MemoryStream(e.Rtf));
            }
            else if (e.Kind == Entry.Files)
            {
                StringCollection c = new StringCollection();
                foreach (string p in e.Text.Split('\n')) if (Exists(p)) c.Add(p);
                if (c.Count == 0) { Host.Say(T("Datei gibt es nicht mehr", "File no longer exists", "El archivo ya no existe"), false); return false; }
                d.SetFileDropList(c);
            }
            else
            {
                byte[] png = Unlock(File.ReadAllBytes(ImageFile(e.Text)));
                img = Image.FromStream(new MemoryStream(png));
                d.SetImage(img);
                d.SetData("PNG", false, new MemoryStream(png));      // behaelt durchsichtige Stellen
            }
            Clipboard.SetDataObject(d, true, 5, 40);
            ownSeq = Win.GetClipboardSequenceNumber();
            return true;
        }
        catch (Exception ex) { Host.Say(ex.Message, false); return false; }
        finally { if (img != null) img.Dispose(); }
    }

    internal void Paste(Entry e, bool plain, bool copyOnly, IntPtr to)
    {
        if (!Put(e, plain)) return;
        if (Items.Remove(e)) { Items.Insert(0, e); SaveSoon(); }
        pasteTo = to;
        pasteTries = 0;
        if (!copyOnly && to != IntPtr.Zero) Win.SetForegroundWindow(to);      // solange das eigene Fenster vorn ist, erlaubt Windows das
        if (Form != null) Form.Close();
        if (copyOnly || to == IntPtr.Zero) Copied(); else pasteTimer.Start();
    }

    void Copied() { Host.Say(T("Kopiert", "Copied", "Copiado"), true); }

    void PasteTick()
    {
        if (Win.GetForegroundWindow() == pasteTo) { pasteTimer.Stop(); Win.SendPaste(); }
        else if (++pasteTries > 12) { pasteTimer.Stop(); Copied(); }          // das Fenster kam nicht nach vorn: nur kopiert
    }

    // ---- Speichern ----
    static byte[] Lock(byte[] b) { return ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser); }
    internal static byte[] Unlock(byte[] b) { return ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser); }

    void SaveSoon() { if (!stopped) { saveTimer.Stop(); saveTimer.Start(); } }

    static void Bytes(BinaryWriter w, byte[] b) { w.Write(b == null ? 0 : b.Length); if (b != null) w.Write(b); }
    static byte[] Bytes(BinaryReader r) { int n = r.ReadInt32(); return n == 0 ? null : r.ReadBytes(n); }

    void SaveHistory(bool now)
    {
        Entry[] all = Items.ToArray();
        int no = ++saveNo;
        WaitCallback work = delegate
        {
            lock (disk)
            {
                if (no < savedNo) return;          // ein neuerer Stand ist schon geschrieben
                savedNo = no;
                try
                {
                    using (MemoryStream m = new MemoryStream())
                    using (BinaryWriter w = new BinaryWriter(m))
                    {
                        w.Write(1);
                        w.Write(all.Length);
                        foreach (Entry e in all)
                        {
                            w.Write(e.Kind);
                            w.Write(e.Text);
                            Bytes(w, e.Html);
                            Bytes(w, e.Rtf);
                            w.Write(e.W);
                            w.Write(e.H);
                            w.Write(e.Time.Ticks);
                        }
                        w.Flush();
                        Replace(HistoryFile, Lock(m.ToArray()));
                    }
                }
                catch { }
            }
        };
        if (now) work(null); else ThreadPool.QueueUserWorkItem(work);
    }

    // Erst daneben schreiben: ein Absturz mittendrin laesst die alte Datei heil
    static void Replace(string path, byte[] b)
    {
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, b);
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    void LoadHistory()
    {
        if (File.Exists(HistoryFile))
            try
            {
                using (BinaryReader r = new BinaryReader(new MemoryStream(Unlock(File.ReadAllBytes(HistoryFile)))))
                {
                    r.ReadInt32();
                    for (int n = r.ReadInt32(); n > 0; n--)
                    {
                        Entry e = new Entry();
                        e.Kind = r.ReadInt32();
                        e.Text = r.ReadString();
                        e.Html = Bytes(r);
                        e.Rtf = Bytes(r);
                        e.W = r.ReadInt32();
                        e.H = r.ReadInt32();
                        e.Time = new DateTime(r.ReadInt64());
                        if (e.Kind != Entry.Img || File.Exists(ImageFile(e.Text))) Items.Add(e);
                    }
                }
            }
            catch { }        // anderer Benutzer oder kaputt: leer anfangen
        try
        {
            foreach (string p in Directory.GetFiles(Host.Folder, "*.img"))      // Bilder ohne Eintrag
            {
                string id = Path.GetFileNameWithoutExtension(p);
                if (!Items.Exists(delegate(Entry e) { return e.Text == id; })) File.Delete(p);
            }
        }
        catch { }
    }

    // Snippets.txt: "# Titel", darunter der Text. Textzeilen, die mit # oder \ anfangen, tragen ein \ davor.
    void LoadSnippets()
    {
        if (!File.Exists(SnippetFile)) return;
        try
        {
            Snippet s = null;
            List<string> lines = new List<string>();
            foreach (string line in File.ReadAllLines(SnippetFile))
            {
                if (line.StartsWith("#"))
                {
                    if (s != null) s.Text = string.Join("\r\n", lines.ToArray());
                    lines.Clear();
                    Snippets.Add(s = new Snippet { Title = line.Substring(1).Trim() });
                }
                else if (s != null) lines.Add(line.StartsWith("\\") ? line.Substring(1) : line);
            }
            if (s != null) s.Text = string.Join("\r\n", lines.ToArray());
        }
        catch (Exception ex) { snippetsUnread = true; Host.Say(ex.Message, false); }
    }

    internal void SaveSnippets()
    {
        try
        {
            if (snippetsUnread) throw new IOException(SnippetFile);
            StringBuilder sb = new StringBuilder();
            foreach (Snippet s in Snippets)
            {
                sb.Append("# ").Append(s.Title).Append("\r\n");
                foreach (string line in s.Text.Replace("\r\n", "\n").Split('\n'))
                    sb.Append(line.StartsWith("#") || line.StartsWith("\\") ? "\\" : "").Append(line).Append("\r\n");
            }
            Replace(SnippetFile, Encoding.UTF8.GetBytes(sb.ToString()));
        }
        catch (Exception ex) { Host.Say(ex.Message, false); }
    }

    // Kleines Bild fuer die Liste, im Hintergrund
    internal void AskThumb(Entry e, int w, int h)
    {
        if (e.Asked) return;
        e.Asked = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Bitmap b = null;
            try
            {
                using (MemoryStream m = new MemoryStream(Unlock(File.ReadAllBytes(ImageFile(e.Text)))))
                using (Image img = Image.FromStream(m, false, false))
                {
                    double k = Math.Min(1, Math.Min((double)w / img.Width, (double)h / img.Height));
                    b = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
                    using (Graphics g = Graphics.FromImage(b)) Ui.Scale(g, img, new Rectangle(0, 0, b.Width, b.Height), new Rectangle(0, 0, img.Width, img.Height), InterpolationMode.HighQualityBicubic);
                }
            }
            catch { return; }
            Host.Post(delegate
            {
                if (Form == null || !Items.Contains(e)) { b.Dispose(); return; }
                e.Thumb = b;
                Form.Invalidate();
            });
        });
    }
}

// Textbaustein anlegen oder aendern
sealed class SnippetForm : DarkDialog
{
    readonly TextBox title = new TextBox(), text = new TextBox();
    public string TitleText { get { return title.Text.Trim(); } }
    public string BodyText { get { return text.Text; } }

    public SnippetForm(ClipboardAddon a, Snippet s) : base("Snipshot", 21.5f)
    {
        MakeLabel(a.T("Textbaustein", "Snippet", "Fragmento"), big, Ui.Text, f, f * 2, w);
        Label l = MakeLabel(a.T("Name (freiwillig)", "Name (optional)", "Nombre (opcional)"), font, Ui.Sub, f * 7 / 2, f * 3 / 2, w);
        Style(title, s.Title, f * 5, f * 2);
        title.MaxLength = 80;
        MakeLabel(a.T("Text", "Text", "Texto"), font, Ui.Sub, f * 15 / 2, f * 3 / 2, w);
        text.Multiline = true;
        text.AcceptsReturn = true;
        text.MaxLength = 0;
        text.ScrollBars = ScrollBars.Vertical;
        Style(text, s.Text, f * 9, f * 9);
        MakeLabel(a.T("Liegt lesbar auf deinem PC. Bitte keine Passwörter.", "Stored as readable text on your PC. No passwords, please.", "Se guarda como texto legible en tu PC. No guardes contraseñas."), font, Ui.Sub, f * 37 / 2, f * 3 / 2, w);
        Button ok = MakeButton(a.T("Speichern", "Save", "Guardar"), w / 2 - bw - f / 2, f * 41 / 2, bw, bh);
        ok.Click += delegate { if (text.Text.Trim().Length > 0) DialogResult = DialogResult.OK; else text.Focus(); };
        CancelButton = MakeButton(a.T("Abbrechen", "Cancel", "Cancelar"), w / 2 + f / 2, f * 41 / 2, bw, bh);
        Shown += delegate { if (s.Text.Length > 0) title.Focus(); else text.Focus(); };
    }

    void Style(TextBox b, string value, int y, int h)
    {
        b.Text = value;
        b.BorderStyle = BorderStyle.FixedSingle;
        b.BackColor = Ui.Card;
        b.ForeColor = Ui.Text;
        b.Bounds = new Rectangle(f * 2, y, w - f * 4, h);
        Controls.Add(b);
    }
}

sealed class ClipForm : Form
{
    const int Rows = 9;
    readonly ClipboardAddon a;
    readonly IntPtr before;
    readonly int f, rh, pad, listY, tabY, tabH, footY;
    readonly Font font, bold, small;
    readonly TextBox box = new TextBox();
    readonly StringFormat two = new StringFormat(StringFormat.GenericTypographic), one;
    readonly RectangleF[] tabs = new RectangleF[2];
    readonly List<object> shown = new List<object>();        // Entry oder Snippet
    int tab, sel, top, hover = -1;
    Point lastMouse;
    public bool Busy;                                         // ein eigener Dialog ist offen: nicht schliessen

    public ClipForm(ClipboardAddon addon, IntPtr before)
    {
        a = addon;
        this.before = before;
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        f = Math.Max(13, Math.Min(wa.Width, wa.Height) / 80);
        font = Ui.Regular(f);
        bold = Ui.Strong(f);
        small = Ui.Regular(f * 0.82f);
        two.Trimming = StringTrimming.EllipsisCharacter;
        two.FormatFlags = StringFormatFlags.LineLimit;
        two.LineAlignment = StringAlignment.Center;
        one = new StringFormat(two);
        one.FormatFlags |= StringFormatFlags.NoWrap;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Text = "Snipshot – " + a.Name;
        BackColor = Ui.Panel;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        pad = f;
        rh = (int)(f * 3.5f);
        tabY = pad + (int)(f * 2.8f) + f / 2;
        tabH = (int)(f * 2.2f);
        listY = tabY + tabH + f / 2;
        footY = listY + Rows * rh + f / 2;
        ClientSize = new Size(Math.Min(f * 42, wa.Width - 20), footY + (int)(f * 2.4f));
        Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + Math.Max(0, (wa.Height - Height) / 2));

        box.BorderStyle = BorderStyle.None;
        box.BackColor = Ui.Card;
        box.ForeColor = Ui.Text;
        box.Font = Ui.Regular(f * 1.15f);
        box.SetBounds(pad + f * 3, pad + (int)(f * 2.8f - box.Height) / 2, ClientSize.Width - 2 * pad - f * 4, box.Height);
        box.TextChanged += delegate { sel = top = 0; Reload(); };
        Controls.Add(box);
        box.HandleCreated += delegate { Win.SendMessage(box.Handle, 0x1501, (IntPtr)1, a.T("Suchen", "Search", "Buscar")); };      // grauer Hinweis im leeren Feld
        Reload();
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ClassStyle |= 0x20000; p.ExStyle |= 0x80; return p; }      // Schatten, nicht in Alt+Tab
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        try { Win.DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }      // runde Ecken, nur Windows 11
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!Busy) BeginInvoke((MethodInvoker)delegate { if (!Busy && !IsDisposed && Visible) Close(); });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { box.Font.Dispose(); font.Dispose(); bold.Dispose(); small.Dispose(); two.Dispose(); one.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- Liste ----
    static bool Has(string text, string[] words)
    {
        foreach (string w in words) if (text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) < 0) return false;
        return true;
    }

    string ImageLabel(Entry e) { return a.T("Bild", "Image", "Imagen") + " " + e.W + " × " + e.H; }

    // Alle Woerter der Suche muessen vorkommen, in beliebiger Reihenfolge
    public void Reload()
    {
        object old = sel < shown.Count ? shown[sel] : null;
        bool keep = sel > 0;
        shown.Clear();
        string[] words = box.Text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (tab == 0) { foreach (Entry e in a.Items) if (Has(e.Kind == Entry.Img ? ImageLabel(e) : e.Text, words)) shown.Add(e); }
        else foreach (Snippet s in a.Snippets) if (Has(s.Title + "\n" + s.Text, words)) shown.Add(s);
        int at = keep ? shown.IndexOf(old) : -1;
        Select(at >= 0 ? at : sel);
        Invalidate();
    }

    void Select(int i)
    {
        sel = Math.Max(0, Math.Min(shown.Count - 1, i));
        if (sel < top) top = sel;
        if (sel >= top + Rows) top = sel - Rows + 1;
        top = Math.Max(0, Math.Min(top, shown.Count - Rows));
        Invalidate();
    }

    void SetTab(int t)
    {
        tab = t;
        sel = top = 0;
        Reload();
    }

    object Current { get { return sel >= 0 && sel < shown.Count ? shown[sel] : null; } }

    void Use(int i, bool plain, bool copyOnly)
    {
        if (i < 0 || i >= shown.Count) return;
        Snippet s = shown[i] as Snippet;
        a.Paste(s != null ? new Entry { Text = s.Text } : (Entry)shown[i], plain, copyOnly, before);
    }

    void DeleteCurrent()
    {
        Entry e = Current as Entry;
        Snippet s = Current as Snippet;
        if (e != null) a.Remove(e);
        else if (s != null)
        {
            Busy = true;
            bool yes = MessageBox.Show(this, a.T("Diesen Textbaustein löschen?", "Delete this snippet?", "¿Borrar este fragmento?"), "Snipshot", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
            Back();
            if (!yes) return;
            a.Snippets.Remove(s);
            a.SaveSnippets();
        }
        Reload();
    }

    void Back() { Activate(); box.Focus(); Busy = false; }

    // s: aendern; null: neuer Baustein mit dem Text start
    void EditSnippet(Snippet s, string start)
    {
        Busy = true;
        using (SnippetForm d = new SnippetForm(a, s ?? new Snippet { Text = start }))
            if (d.ShowDialog(this) == DialogResult.OK)
            {
                if (s == null) a.Snippets.Insert(0, s = new Snippet());
                s.Title = d.TitleText;
                s.Text = d.BodyText;
                a.SaveSnippets();
                box.Text = "";
                SetTab(1);
                Select(shown.IndexOf(s));
            }
        Back();
    }

    void KeepCurrent()
    {
        Entry e = Current as Entry;
        if (e != null && e.Kind != Entry.Img) EditSnippet(null, e.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
    }

    // ---- Tasten und Maus ----
    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        Keys key = k & Keys.KeyCode;
        bool ctrl = (k & Keys.Control) != 0, shift = (k & Keys.Shift) != 0, alt = (k & Keys.Alt) != 0;
        if (alt) return base.ProcessCmdKey(ref msg, k);
        if (key == Keys.Escape) { if (box.TextLength > 0) box.Text = ""; else Close(); }
        else if (key == Keys.Enter) Use(sel, shift, false);
        else if (key == Keys.Down) Select(sel + 1);
        else if (key == Keys.Up) Select(sel - 1);
        else if (key == Keys.PageDown) Select(sel + Rows);
        else if (key == Keys.PageUp) Select(sel - Rows);
        else if (key == Keys.Tab) SetTab(1 - tab);
        else if (key == Keys.Delete && box.SelectionLength == 0 && box.SelectionStart == box.TextLength) DeleteCurrent();
        else if (key == Keys.F2 && Current is Snippet) EditSnippet((Snippet)Current, null);
        else if (ctrl && !shift && key >= Keys.D1 && key <= Keys.D9) Use(top + (key - Keys.D1), false, false);
        else if (ctrl && !shift && key == Keys.C && box.SelectionLength == 0) Use(sel, false, true);
        else if (ctrl && !shift && key == Keys.B) KeepCurrent();
        else if (ctrl && !shift && key == Keys.N) EditSnippet(null, "");
        else return base.ProcessCmdKey(ref msg, k);
        return true;
    }

    int RowAt(Point p)
    {
        if (p.Y < listY || p.X < pad || p.X >= ClientSize.Width - pad) return -1;
        int i = (p.Y - listY) / rh;
        return i < Rows && top + i < shown.Count ? top + i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Location == lastMouse) return;         // Fenster erschien unter dem ruhenden Zeiger
        bool first = lastMouse.IsEmpty;
        lastMouse = e.Location;
        int t = -1;
        for (int i = 0; i < 2; i++) if (tabs[i].Contains(e.Location)) t = i;
        if (t != hover) { hover = t; Invalidate(); }
        int r = RowAt(e.Location);
        if (!first && r >= 0 && r != sel) Select(r);
        Cursor = r >= 0 || t >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        top = Math.Max(0, Math.Min(top - Math.Sign(e.Delta) * 3, shown.Count - Rows));
        int r = RowAt(PointToClient(Cursor.Position));
        sel = r >= 0 ? r : Math.Max(top, Math.Min(sel, top + Rows - 1));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        for (int i = 0; i < 2; i++) if (tabs[i].Contains(e.Location)) { SetTab(i); return; }
        int r = RowAt(e.Location);
        if (r < 0) return;
        Select(r);
        if (e.Button == MouseButtons.Right) RowMenu(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int r = RowAt(e.Location);
        if (e.Button == MouseButtons.Left && r >= 0 && r == sel) Use(r, (ModifierKeys & Keys.Shift) != 0, false);
    }

    void RowMenu(Point at)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        m.Renderer = new DarkRenderer();
        Entry e = Current as Entry;
        Snippet s = Current as Snippet;
        m.Items.Add(a.T("Einfügen", "Paste", "Pegar"), null, delegate { Use(sel, false, false); });
        if (e != null && (e.Html != null || e.Rtf != null)) m.Items.Add(a.T("Ohne Formatierung einfügen", "Paste as plain text", "Pegar sin formato"), null, delegate { Use(sel, true, false); });
        m.Items.Add(a.T("Nur kopieren", "Copy only", "Solo copiar"), null, delegate { Use(sel, false, true); });
        m.Items.Add(new ToolStripSeparator());
        if (e != null && e.Kind != Entry.Img) m.Items.Add(a.T("Als Textbaustein merken …", "Keep as snippet …", "Guardar como fragmento …"), null, delegate { KeepCurrent(); });
        if (s != null) m.Items.Add(a.T("Bearbeiten …", "Edit …", "Editar …"), null, delegate { EditSnippet(s, null); });
        m.Items.Add(a.T("Löschen", "Delete", "Eliminar"), null, delegate { DeleteCurrent(); });
        m.Closed += delegate { BeginInvoke((MethodInvoker)m.Dispose); };
        m.Show(this, at);
    }

    // ---- Zeichnen ----
    // Die ersten zwei nicht leeren Zeilen, ohne Einrueckung
    static string Preview(string s)
    {
        StringBuilder sb = new StringBuilder();
        int lines = 0;
        foreach (string raw in s.Substring(0, Math.Min(s.Length, 2000)).Split('\n'))
        {
            string l = raw.Trim().Replace('\t', ' ');
            if (l.Length == 0) continue;
            if (lines > 0) sb.Append('\n');
            sb.Append(l.Length > 300 ? l.Substring(0, 300) : l);
            if (++lines == 2) break;
        }
        return sb.ToString();
    }

    string When(DateTime t)
    {
        int days = (DateTime.Today - t.Date).Days;
        if (days <= 0) return t.ToString("HH:mm");
        if (days == 1) return a.T("gestern", "yesterday", "ayer");
        return t.ToString(a.T("dd.MM.", "MMM d", "dd/MM"), System.Globalization.CultureInfo.InvariantCulture);
    }

    void Draw(Graphics g, string s, Font ft, Color c, RectangleF r, StringFormat how)
    {
        using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, ft, b, r, how);
    }

    protected override void OnPaint(PaintEventArgs pe)
    {
        Graphics g = pe.Graphics;
        g.Clear(Ui.Panel);
        Ui.Soft(g);
        int w = ClientSize.Width;

        // Suchfeld
        RectangleF field = new RectangleF(pad, pad, w - 2 * pad, f * 2.8f);
        Ui.FillRound(g, Ui.Card, field, f * 0.5f);
        Ui.EdgeRound(g, Ui.Edge(30), 1, field, f * 0.5f);
        float ix = pad + f * 0.95f, iy = pad + f * 0.85f;
        using (Pen p = Ui.RoundPen(Ui.Sub, f / 8f))
        {
            g.DrawEllipse(p, ix, iy, f * 0.85f, f * 0.85f);
            g.DrawLine(p, ix + f * 0.75f, iy + f * 0.75f, ix + f * 1.15f, iy + f * 1.15f);
        }

        // Reiter
        float x = pad;
        for (int i = 0; i < 2; i++)
        {
            string name = i == 0 ? a.T("Verlauf", "History", "Historial") : a.T("Textbausteine", "Snippets", "Fragmentos");
            string n = (i == 0 ? a.Items.Count : a.Snippets.Count).ToString();
            float nw = Ui.TextW(g, name, bold), cw = Ui.TextW(g, n, small);
            tabs[i] = new RectangleF(x, tabY, nw + cw + f * 1.9f, tabH);
            if (i == tab || i == hover) Ui.FillRound(g, i == tab ? Ui.Key : Ui.Card, tabs[i], f * 0.5f);
            Ui.Str(g, name, bold, i == tab ? Ui.Text : Ui.Sub, x + f * 0.7f, tabY, tabH);
            Ui.Str(g, n, small, Ui.Sub, x + f * 1.2f + nw, tabY, tabH);
            x += tabs[i].Width + f * 0.4f;
        }
        if (a.Paused)
        {
            string s = a.T("Mitschreiben ist aus", "Recording is paused", "Registro en pausa");
            Ui.Str(g, s, small, Ui.Warn, w - pad - Ui.TextW(g, s, small), tabY, tabH);
        }

        for (int i = 0; i < Rows && top + i < shown.Count; i++) Row(g, i, shown[top + i], w);
        if (shown.Count == 0)
        {
            string s = box.TextLength > 0 ? a.T("Nichts gefunden", "Nothing found", "Nada encontrado")
                : tab == 0 ? a.T("Noch nichts kopiert", "Nothing copied yet", "Aún no hay nada copiado")
                : a.T("Noch keine Textbausteine. Strg+N legt einen an.", "No snippets yet. Ctrl+N creates one.", "Aún no hay fragmentos. Ctrl+N crea uno.");
            Ui.StrC(g, s, font, Ui.Sub, new RectangleF(0, listY, w, Rows * rh));
        }
        if (shown.Count > Rows)
        {
            float all = Rows * rh, bar = Math.Max(f * 2, all * Rows / shown.Count);
            Ui.FillRound(g, Ui.Hover(50), new RectangleF(w - pad * 0.65f, listY + (all - bar) * top / (shown.Count - Rows), f * 0.3f, bar), f * 0.15f);
        }

        // Tasten
        string ctrl = a.T("Strg", "Ctrl", "Ctrl"), del = a.T("Entf", "Del", "Supr"), shift = a.T("Umschalt", "Shift", "Mayús");
        string[] hints = tab == 0
            ? new string[] { "Enter", a.T("einfügen", "paste", "pegar"), shift + "+Enter", a.T("ohne Format", "plain", "sin formato"), ctrl + "+B", a.T("als Baustein", "as snippet", "como fragmento"), del, a.T("löschen", "delete", "eliminar") }
            : new string[] { "Enter", a.T("einfügen", "paste", "pegar"), ctrl + "+N", a.T("neu", "new", "nuevo"), "F2", a.T("ändern", "edit", "editar"), del, a.T("löschen", "delete", "eliminar") };
        x = pad;
        float ch = f * 1.5f, cy = footY + f * 0.1f;
        for (int i = 0; i < hints.Length; i += 2)
        {
            int cw = Ui.CapW(g, small, hints[i], ch);
            Ui.Cap(g, small, hints[i], new RectangleF(x, cy, cw, ch));
            x += cw + f * 0.4f;
            Ui.Str(g, hints[i + 1], small, Ui.Sub, x, cy, ch);
            x += Ui.TextW(g, hints[i + 1], small) + f;
        }
        Ui.Frame(g, Ui.Edge(36), 1, 0, 0, w - 1, ClientSize.Height - 1);
    }

    void Row(Graphics g, int i, object o, int w)
    {
        RectangleF r = new RectangleF(pad, listY + i * rh, w - 2 * pad, rh - f * 0.25f);
        bool on = top + i == sel;
        if (on)
        {
            Ui.FillRound(g, Ui.CardHot, r, f * 0.5f);
            Ui.FillRound(g, Ui.Accent, new RectangleF(r.X, r.Y + r.Height * 0.25f, f * 0.22f, r.Height * 0.5f), f * 0.11f);
        }
        Ui.StrC(g, (i + 1).ToString(), small, Ui.Sub, new RectangleF(r.X + f * 0.3f, r.Y, f * 1.6f, r.Height));
        Entry e = o as Entry;
        Snippet s = o as Snippet;
        float x = r.X + f * 2.2f, right = r.Right - f * 0.7f, half = r.Height / 2;
        if (e != null)
        {
            string t = When(e.Time);
            float tw = Ui.TextW(g, t, small);
            Ui.Str(g, t, small, Ui.Sub, right - tw, r.Y, r.Height);
            right -= tw + f;
        }
        RectangleF up = new RectangleF(x, r.Y + f * 0.15f, right - x, half), down = new RectangleF(x, r.Y + half - f * 0.1f, right - x, half);
        if (s != null)
        {
            if (s.Title.Length == 0) Draw(g, Preview(s.Text), font, Ui.Text, new RectangleF(x, r.Y, right - x, r.Height), two);
            else
            {
                Draw(g, s.Title, bold, Ui.Text, up, one);
                Draw(g, Preview(s.Text).Replace("\n", "  "), small, Ui.Sub, down, one);
            }
        }
        else if (e.Kind == Entry.Img)
        {
            int bw = f * 5, bh = (int)(r.Height - f * 0.5f);
            if (e.Thumb == null) a.AskThumb(e, bw, bh);
            else g.DrawImage(e.Thumb, x, r.Y + (r.Height - e.Thumb.Height) / 2, e.Thumb.Width, e.Thumb.Height);
            Draw(g, ImageLabel(e), font, Ui.Text, new RectangleF(x + bw + f, r.Y, right - x - bw - f, r.Height), one);
        }
        else if (e.Kind == Entry.Files)
        {
            string[] p = e.Text.Split('\n');
            string names = "";
            for (int k = 0; k < p.Length && k < 8; k++) names += (k > 0 ? ", " : "") + Path.GetFileName(p[k].TrimEnd('\\'));
            Draw(g, names, font, Ui.Text, up, one);
            Draw(g, (p.Length > 1 ? p.Length + a.T(" Dateien in ", " files in ", " archivos en ") : "") + Path.GetDirectoryName(p[0]), small, Ui.Sub, down, one);
        }
        else Draw(g, Preview(e.Text), font, Ui.Text, new RectangleF(x, r.Y, right - x, r.Height), two);
    }
}
