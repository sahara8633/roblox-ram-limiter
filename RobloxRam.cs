using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

static class Native
{
    const uint HardMaxOn = 6;   // min soft, max hard
    const uint HardMaxOff = 10; // min soft, max soft
    const uint HardMaxFlag = 4;

    [StructLayout(LayoutKind.Sequential)]
    public class MemoryStatus
    {
        public uint Length = 64;
        public uint Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessWorkingSetSizeEx(IntPtr h, IntPtr min, IntPtr max, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessWorkingSetSizeEx(IntPtr h, out IntPtr min, out IntPtr max, out uint flags);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")]
    public static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr h, int cmd);

    public static void BringToFront(IntPtr h)
    {
        if (IsIconic(h)) ShowWindowAsync(h, 9); // restore
        SetForegroundWindow(h);
    }
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    // Returns 0 on success, otherwise the Windows error code.
    public static int SetLimit(int pid, long maxBytes, bool on)
    {
        IntPtr h = OpenProcess(0x1100, false, pid);
        if (h == IntPtr.Zero) return Marshal.GetLastWin32Error();
        bool ok = SetProcessWorkingSetSizeEx(h, new IntPtr(50L << 20), new IntPtr(maxBytes), on ? HardMaxOn : HardMaxOff);
        int error = ok ? 0 : Marshal.GetLastWin32Error();
        CloseHandle(h);
        return error;
    }

    // Returns the active hard limit in bytes, 0 if there is none, -1 if unknown.
    public static long GetLimit(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return -1;
        IntPtr min, max;
        uint flags;
        bool ok = GetProcessWorkingSetSizeEx(h, out min, out max, out flags);
        CloseHandle(h);
        if (!ok) return -1;
        return (flags & HardMaxFlag) != 0 ? max.ToInt64() : 0;
    }
}

// Roblox keeps one frame cap for all windows in its own settings file and reads it at startup.
static class FrameCap
{
    static readonly Regex Cap = new Regex("(<int name=\"FramerateCap\">)(-?\\d+)(</int>)");

    public static string DefaultPath()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox", "GlobalBasicSettings_13.xml");
    }

    public static int Read(string path)
    {
        Match m = Cap.Match(File.ReadAllText(path));
        if (!m.Success) throw new InvalidDataException(L.T("프레임 항목이 없어요", "the frame rate setting is missing"));
        return int.Parse(m.Groups[2].Value);
    }

    public static void Write(string path, int fps)
    {
        string text = File.ReadAllText(path);
        if (!Cap.IsMatch(text)) throw new InvalidDataException(L.T("프레임 항목이 없어요", "the frame rate setting is missing"));
        string backup = path + ".bak";
        if (!File.Exists(backup)) File.Copy(path, backup);
        File.WriteAllText(path, Cap.Replace(text, "${1}" + fps + "${3}", 1), new UTF8Encoding(false));
    }
}

// Interface language: follows Windows until the user picks one.
static class L
{
    public static bool English;

    public static void Load()
    {
        int korean = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? 0 : 1;
        English = Settings.Get("English", korean) != 0;
    }

    public static string T(string korean, string english) { return English ? english : korean; }
}

// Remembers the last choices and the "start with Windows" entry for the current user.
static class Settings
{
    const string AppKey = @"Software\RobloxRam";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "RobloxRam";

    public static int Get(string name, int fallback)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppKey))
        {
            object v = k == null ? null : k.GetValue(name);
            return v is int ? (int)v : fallback;
        }
    }

    public static void Set(string name, int value)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppKey)) k.SetValue(name, value);
    }

    public static bool StartsWithWindows
    {
        get
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunName) != null;
        }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }
    }
}

// A normal checkbox list toggles the check on double-click; here double-click opens the row instead.
class WindowList : ListView
{
    public event Action<ListViewItem> RowOpened;

    public WindowList() { DoubleBuffered = true; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x203) // WM_LBUTTONDBLCLK
        {
            long p = m.LParam.ToInt64();
            ListViewHitTestInfo hit = HitTest((short)(p & 0xFFFF), (short)((p >> 16) & 0xFFFF));
            if (hit.Item != null && hit.Location != ListViewHitTestLocations.StateImage)
            {
                if (RowOpened != null) RowOpened(hit.Item);
                return;
            }
            m.Msg = 0x201; // fast clicks on the checkbox stay ordinary clicks
        }
        base.WndProc(ref m);
    }
}

class MainForm : Form
{
    const double GB = 1024.0 * 1024 * 1024;
    const int AutoDelaySeconds = 60; // let a new window finish loading first

    readonly NumericUpDown size = new NumericUpDown();
    readonly ComboBox fps = new ComboBox();
    readonly CheckBox auto = new CheckBox();
    readonly CheckBox startup = new CheckBox();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly WindowList list = new WindowList();
    readonly Label total = new Label();
    readonly Label status = new Label();
    readonly Timer timer = new Timer();
    readonly Dictionary<int, DateTime> firstSeen = new Dictionary<int, DateTime>();
    readonly HashSet<int> autoDone = new HashSet<int>(); // windows auto-apply must leave alone
    long activeLimit; // size for newly opened windows, 0 = auto-apply off

    readonly List<Action> texts = new List<Action>(); // re-run when the language changes
    bool startHidden;
    public static readonly int ShowMessage = Native.RegisterWindowMessage("RobloxRam.Show");

    public MainForm(bool hidden)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Bind("로블록스 램 제한", "Roblox RAM Limiter", s => { Text = s; tray.Text = s; });
        Font = new Font("Malgun Gothic", 10);
        ClientSize = new Size(420, 446);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Label l1 = new Label();
        Bind("창 1개당 최대 램", "RAM per window", s => l1.Text = s);
        l1.SetBounds(16, 19, 130, 24);
        size.SetBounds(150, 16, 80, 26);
        size.DecimalPlaces = 1;
        size.Increment = 0.5m;
        size.Minimum = 0.5m;
        size.Maximum = 16m;
        size.Value = 1m;
        Bind("램 크기", "RAM size", s => size.AccessibleName = s);
        Label l2 = new Label();
        l2.Text = "GB";
        l2.SetBounds(236, 19, 40, 24);

        Button apply = new Button();
        Bind("적용", "Apply", s => apply.Text = s);
        apply.SetBounds(16, 54, 188, 40);
        apply.Click += delegate { ApplyAll(); };
        Button release = new Button();
        Bind("적용 풀기", "Remove limit", s => release.Text = s);
        release.SetBounds(216, 54, 188, 40);
        release.Click += delegate { ReleaseAll(); };
        AcceptButton = apply;

        auto.Checked = true;
        auto.SetBounds(16, 104, 390, 26);

        Bind("컴퓨터 켤 때 자동 실행 (트레이)", "Start with Windows (in tray)", s => startup.Text = s);
        startup.SetBounds(16, 132, 290, 26);

        LinkLabel help = new LinkLabel();
        help.SetBounds(310, 134, 94, 24);
        help.TextAlign = ContentAlignment.TopRight;
        Bind("도움말", "Help", s => help.Text = s);
        help.LinkClicked += delegate { MessageBox.Show(this, HelpText(), Text); };

        Label l3 = new Label();
        Bind("최대 프레임", "Max FPS", s => l3.Text = s);
        l3.SetBounds(16, 173, 130, 24);
        fps.SetBounds(150, 169, 80, 26);
        fps.DropDownStyle = ComboBoxStyle.DropDownList;
        Bind("최대 프레임 값", "Max FPS value", s => fps.AccessibleName = s);
        fps.Items.AddRange(new object[] { 20, 30, 60, 120, 144, 240 });
        Button saveFps = new Button();
        Bind("프레임 저장", "Save FPS", s => saveFps.Text = s);
        saveFps.SetBounds(244, 166, 160, 32);
        saveFps.Click += delegate { SaveFps(); };

        list.SetBounds(16, 210, 388, 150);
        list.View = View.Details;
        list.CheckBoxes = true;
        list.RowOpened += OpenRow;
        list.FullRowSelect = true;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.Columns.Add("", 130);
        Bind("로블록스 창", "Roblox window", s => list.Columns[0].Text = s);
        list.Columns.Add("", 110);
        Bind("쓰는 램", "RAM in use", s => list.Columns[1].Text = s);
        list.Columns.Add("", 120);
        Bind("제한", "Limit", s => list.Columns[2].Text = s);

        total.SetBounds(16, 370, 388, 24);
        status.SetBounds(16, 396, 388, 44);
        Bind("체크한 창에만 적용돼요. 더블클릭하면 그 로블록스 창이 앞으로 나와요.",
            "Only checked windows are changed. Double-click a row to bring that Roblox window to the front.", s => status.Text = s);

        LinkLabel language = new LinkLabel();
        language.SetBounds(300, 19, 104, 24);
        language.TextAlign = ContentAlignment.TopRight;
        Bind("English", "한국어", s => language.Text = s);
        language.LinkClicked += delegate { SwitchLanguage(); };

        Controls.AddRange(new Control[] { l1, size, l2, language, apply, release, auto, startup, help, l3, fps, saveFps, list, total, status });
        ResumeLayout(false);

        timer.Interval = 2000;
        timer.Tick += delegate { RefreshView(); };

        ContextMenuStrip menu = new ContextMenuStrip();
        Bind("열기", "Open", menu.Items.Add("", null, delegate { ShowWindow(); }));
        Bind("적용", "Apply", menu.Items.Add("", null, delegate { ApplyAll(); }));
        Bind("적용 풀기", "Remove limit", menu.Items.Add("", null, delegate { ReleaseAll(); }));
        Bind("종료", "Exit", menu.Items.Add("", null, delegate { Close(); }));
        using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) Icon = new Icon(s);
        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowWindow(); };
        tray.Visible = true;
        FormClosed += delegate { tray.Visible = false; tray.Dispose(); Application.Exit(); };

        LoadSettings();
        startHidden = hidden;
        IntPtr created = Handle; // the window must exist even while hidden, to receive ShowMessage
        LoadFps();
        RefreshView();
        timer.Start();
    }

    void Bind(string korean, string english, Action<string> set)
    {
        Action update = delegate { set(L.T(korean, english)); };
        texts.Add(update);
        update();
    }

    void Bind(string korean, string english, ToolStripItem item)
    {
        Bind(korean, english, s => item.Text = s);
    }

    static string HelpText()
    {
        return L.T(
            "렉을 줄이려면\n"
            + "• 로블록스를 1개만 켜거나 램이 넉넉하면 제한하지 마세요.\n"
            + "• 직접 플레이하는 창은 체크를 끄세요. 꼭 걸어야 하면 3GB 이상으로 하세요.\n"
            + "• 플레이 도중에 걸었다 풀었다 하지 마세요.\n\n"
            + "적용을 풀었는데 램이 그대로예요\n"
            + "• '제한' 칸이 '없음'이면 풀린 거예요.\n"
            + "• 밀려났던 메모리는 게임이 다시 쓸 때 조금씩 돌아와요. 원래 크기까지 안 올라갈 수도 있어요.\n\n"
            + "적용을 푼 뒤 렉이 걸려요\n"
            + "• 메모리를 다시 불러오는 동안 끊길 수 있어요. 로블록스를 껐다 켜면 제일 빨리 없어져요.\n"
            + "• 자동 적용 글자 옆에 GB가 보이면 새로 켠 창은 1분 뒤 다시 제한돼요. 원하지 않으면 체크를 끄세요.",
            "To avoid stutter\n"
            + "• Skip the limit if you run one Roblox window or have plenty of free RAM.\n"
            + "• Uncheck the window you are playing in. If you must limit it, use 3 GB or more.\n"
            + "• Do not apply and remove the limit while you play.\n\n"
            + "RAM stays low after I remove the limit\n"
            + "• The limit is gone if the Limit column says None.\n"
            + "• Memory comes back bit by bit as the game uses it again. It may not return to its old size.\n\n"
            + "The game stutters after I remove the limit\n"
            + "• It can stutter while memory is loaded back. Restarting Roblox is the fastest fix.\n"
            + "• If a GB size shows next to the auto-apply checkbox, new windows are limited after 1 minute. Uncheck it to stop that.");
    }

    void SwitchLanguage()
    {
        L.English = !L.English;
        Settings.Set("English", L.English ? 1 : 0);
        foreach (Action update in texts) update();
        UpdateAutoText();
        RefreshView();
    }

    void LoadSettings()
    {
        decimal mb = Settings.Get("LimitMB", 1024);
        size.Value = Math.Max(size.Minimum, Math.Min(size.Maximum, mb / 1024m));
        auto.Checked = Settings.Get("Auto", 1) != 0;
        startup.Checked = Settings.StartsWithWindows;
        if (Settings.Get("Active", 0) != 0)
        {
            activeLimit = (long)((double)size.Value * GB);
            if (auto.Checked)
                status.Text = size.Value.ToString("0.0") + L.T("GB 자동 적용 중이에요. 켜진 창에는 1분 뒤 걸려요. 바로 걸려면 '적용'을 누르세요.", "GB auto-apply is on. Open windows get it in 1 minute. To limit them now, click Apply.");
        }
        UpdateAutoText();
        auto.CheckedChanged += delegate { Settings.Set("Auto", auto.Checked ? 1 : 0); };
        startup.CheckedChanged += delegate
        {
            try
            {
                Settings.StartsWithWindows = startup.Checked;
                status.Text = startup.Checked ? L.T("컴퓨터를 켜면 트레이에서 자동으로 실행돼요.", "The app will start in the tray with Windows.") : L.T("자동 실행을 껐어요.", "The app will no longer start with Windows.");
            }
            catch (Exception e) { status.Text = L.T("자동 실행을 바꾸지 못했어요: ", "Could not change the startup setting: ") + e.Message; }
        };
    }

    void ShowWindow()
    {
        startHidden = false;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(value && !startHidden);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) Hide();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == ShowMessage) ShowWindow();
        base.WndProc(ref m);
    }

    // Snapshot of Roblox game windows: pid -> RAM in use.
    static SortedDictionary<int, long> FindWindows()
    {
        SortedDictionary<int, long> found = new SortedDictionary<int, long>();
        foreach (Process p in Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero) found[p.Id] = p.WorkingSet64;
            }
            catch (InvalidOperationException) { } // closed while we were looking
            finally { p.Dispose(); }
        }
        return found;
    }

    static string Describe(int error)
    {
        return error == 5 ? L.T("접근이 거부됐어요", "Access was denied.") : L.T("오류 코드 ", "Error code ") + error;
    }

    void LoadFps()
    {
        try
        {
            int current = FrameCap.Read(FrameCap.DefaultPath());
            if (current > 0 && !fps.Items.Contains(current)) fps.Items.Add(current);
            fps.SelectedItem = current > 0 ? current : 60;
        }
        catch (Exception e)
        {
            fps.SelectedItem = 60;
            status.Text = L.T("프레임 설정을 읽지 못했어요: ", "Could not read the FPS setting: ") + e.Message;
        }
    }

    void SaveFps()
    {
        if (FindWindows().Count > 0)
        {
            status.Text = L.T("로블록스를 모두 끈 뒤 프레임을 저장하세요. (켜져 있으면 덮어써질 수 있어요)", "Close all Roblox windows before saving FPS, or Roblox may overwrite it.");
            return;
        }
        try
        {
            FrameCap.Write(FrameCap.DefaultPath(), (int)fps.SelectedItem);
            status.Text = L.T("최대 ", "Saved: max ") + fps.SelectedItem + L.T("프레임으로 저장했어요. 로블록스를 켜면 적용돼요.", " FPS. It takes effect the next time Roblox starts.");
        }
        catch (Exception e)
        {
            status.Text = L.T("프레임을 저장하지 못했어요: ", "Could not save FPS: ") + e.Message;
        }
    }

    void UpdateAutoText()
    {
        auto.Text = L.T("새로 켠 로블록스에도 자동 적용 (", "Also limit new Roblox windows (")
            + (activeLimit > 0 ? (activeLimit / GB).ToString("0.0") + "GB, " : "") + L.T("켜고 1분 뒤)", "after 1 min)");
    }

    void OpenRow(ListViewItem item)
    {
        try
        {
            using (Process p = Process.GetProcessById((int)item.Tag)) Native.BringToFront(p.MainWindowHandle);
        }
        catch (ArgumentException) { } // already closed
        catch (InvalidOperationException) { }
    }

    void ApplyAll() { Run(true); }

    void ReleaseAll() { Run(false); }

    // Applies to or releases the checked windows only.
    void Run(bool on)
    {
        RefreshView();
        long limit = (long)((double)size.Value * GB);
        int all = list.Items.Count, picked = list.CheckedItems.Count, ok = 0, lastError = 0;

        // Only an action on every window changes what new windows get,
        // so giving one window a different size does not spread to the others.
        if (picked == all)
        {
            activeLimit = on ? limit : 0;
            Settings.Set("Active", on ? 1 : 0);
            if (on) Settings.Set("LimitMB", (int)(size.Value * 1024m));
            UpdateAutoText();
        }

        foreach (ListViewItem item in list.CheckedItems)
        {
            int pid = (int)item.Tag;
            // Releasing still needs a valid size; it is only a hint once the hard flag is off.
            int e = Native.SetLimit(pid, on ? limit : (long)GB, on);
            if (e == 0) ok++; else lastError = e;
            autoDone.Add(pid);
        }

        if (all == 0)
            status.Text = on && auto.Checked
                ? L.T("켜진 로블록스가 없어요. 켜면 1분 뒤 자동으로 걸게요.", "No Roblox windows are open. New ones will be limited after 1 minute.")
                : L.T("켜진 로블록스가 없어요.", "No Roblox windows are open.");
        else if (picked == 0)
            status.Text = L.T("체크한 창이 없어요. 목록에서 창을 체크하세요.", "No windows are checked. Check one in the list.");
        else if (ok == picked)
            status.Text = L.T("창 " + ok + "개: ", "Windows: " + ok + ". ") + (on ? size.Value.ToString("0.0") + L.T("GB 제한을 걸었어요.", "GB limit applied.") : L.T("제한을 풀었어요. 램은 천천히 다시 올라가고, 그동안 끊길 수 있어요.", "Limit removed. RAM use climbs back slowly and may stutter meanwhile."));
        else
            status.Text = L.T("창 " + picked + "개 중 " + ok + "개만 성공했어요. ", "Only " + ok + " of " + picked + " windows succeeded. ") + Describe(lastError);
        RefreshView();
    }

    void RefreshView()
    {
        SortedDictionary<int, long> windows = FindWindows();

        for (int r = list.Items.Count - 1; r >= 0; r--)
        {
            int gone = (int)list.Items[r].Tag;
            if (windows.ContainsKey(gone)) continue;
            list.Items.RemoveAt(r);
            firstSeen.Remove(gone);
            autoDone.Remove(gone);
        }
        foreach (int pid in windows.Keys)
        {
            if (firstSeen.ContainsKey(pid)) continue;
            firstSeen[pid] = DateTime.UtcNow;
            ListViewItem item = new ListViewItem(new string[] { "", "", "" });
            item.Tag = pid;
            item.Checked = true;
            list.Items.Add(item);
        }

        for (int r = 0; r < list.Items.Count; r++)
        {
            ListViewItem item = list.Items[r];
            int pid = (int)item.Tag;
            long limit = Native.GetLimit(pid);

            if (!item.Checked) autoDone.Add(pid);
            if (activeLimit > 0 && auto.Checked && !autoDone.Contains(pid)
                && (DateTime.UtcNow - firstSeen[pid]).TotalSeconds >= AutoDelaySeconds)
            {
                autoDone.Add(pid);
                if (limit <= 0) // keep a size that was already set by hand
                {
                    int e = Native.SetLimit(pid, activeLimit, true);
                    status.Text = e == 0 ? L.T("새로 켠 창에 제한을 걸었어요.", "Limited a newly opened window.") : L.T("새로 켠 창에 걸지 못했어요. ", "Could not limit a new window. ") + Describe(e);
                    limit = Native.GetLimit(pid);
                }
            }

            SetCell(r, 0, L.T((r + 1) + "번 (", "#" + (r + 1) + " (") + pid + ")");
            SetCell(r, 1, (windows[pid] / GB).ToString("0.00") + " GB");
            SetCell(r, 2, limit < 0 ? L.T("확인 불가", "Unknown") : limit == 0 ? L.T("없음", "None") : (limit / GB).ToString("0.0") + " GB");
        }

        Native.MemoryStatus m = new Native.MemoryStatus();
        if (Native.GlobalMemoryStatusEx(m))
            total.Text = L.T("PC 전체 램: ", "Total PC RAM: ") + ((m.TotalPhys - m.AvailPhys) / GB).ToString("0.0") + " / "
                + (m.TotalPhys / GB).ToString("0.0") + " GB (" + m.Load + "%)";
    }

    void SetCell(int row, int col, string text)
    {
        ListViewItem.ListViewSubItem cell = list.Items[row].SubItems[col];
        if (cell.Text != text) cell.Text = text;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Native.SetProcessDPIAware();
        L.Load();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool hidden = Array.IndexOf(args, "--tray") >= 0;
        bool first;
        using (Mutex one = new Mutex(true, "RobloxRam.SingleInstance", out first))
        {
            if (first) Application.Run(new MainForm(hidden));
            else if (!hidden) Native.PostMessage(new IntPtr(0xFFFF), MainForm.ShowMessage, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
