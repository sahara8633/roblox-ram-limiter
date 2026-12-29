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
        if (!m.Success) throw new InvalidDataException("프레임 항목이 없어요");
        return int.Parse(m.Groups[2].Value);
    }

    public static void Write(string path, int fps)
    {
        string text = File.ReadAllText(path);
        if (!Cap.IsMatch(text)) throw new InvalidDataException("프레임 항목이 없어요");
        string backup = path + ".bak";
        if (!File.Exists(backup)) File.Copy(path, backup);
        File.WriteAllText(path, Cap.Replace(text, "${1}" + fps + "${3}", 1), new UTF8Encoding(false));
    }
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

    bool startHidden;
    public static readonly int ShowMessage = Native.RegisterWindowMessage("RobloxRam.Show");

    public MainForm(bool hidden)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "로블록스 램 제한";
        Font = new Font("맑은 고딕", 10);
        ClientSize = new Size(420, 446);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Label l1 = new Label();
        l1.Text = "창 1개당 최대 램";
        l1.SetBounds(16, 19, 130, 24);
        size.SetBounds(150, 16, 80, 26);
        size.DecimalPlaces = 1;
        size.Increment = 0.5m;
        size.Minimum = 0.5m;
        size.Maximum = 16m;
        size.Value = 1m;
        size.AccessibleName = "램 크기";
        Label l2 = new Label();
        l2.Text = "GB";
        l2.SetBounds(236, 19, 40, 24);

        Button apply = new Button();
        apply.Text = "적용";
        apply.SetBounds(16, 54, 188, 40);
        apply.Click += delegate { ApplyAll(); };
        Button release = new Button();
        release.Text = "적용 풀기";
        release.SetBounds(216, 54, 188, 40);
        release.Click += delegate { ReleaseAll(); };
        AcceptButton = apply;

        auto.Text = "새로 켠 로블록스에도 자동 적용 (켜고 1분 뒤)";
        auto.Checked = true;
        auto.SetBounds(16, 104, 390, 26);

        startup.Text = "컴퓨터 켤 때 자동 실행 (트레이)";
        startup.SetBounds(16, 132, 390, 26);

        Label l3 = new Label();
        l3.Text = "최대 프레임";
        l3.SetBounds(16, 173, 130, 24);
        fps.SetBounds(150, 169, 80, 26);
        fps.DropDownStyle = ComboBoxStyle.DropDownList;
        fps.AccessibleName = "최대 프레임 값";
        fps.Items.AddRange(new object[] { 20, 30, 60, 120, 144, 240 });
        Button saveFps = new Button();
        saveFps.Text = "프레임 저장";
        saveFps.SetBounds(244, 166, 160, 32);
        saveFps.Click += delegate { SaveFps(); };

        list.SetBounds(16, 210, 388, 150);
        list.View = View.Details;
        list.CheckBoxes = true;
        list.RowOpened += OpenRow;
        list.FullRowSelect = true;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.Columns.Add("로블록스 창", 130);
        list.Columns.Add("쓰는 램", 110);
        list.Columns.Add("제한", 120);

        total.SetBounds(16, 370, 388, 24);
        status.SetBounds(16, 396, 388, 44);
        status.Text = "체크한 창에만 적용돼요. 더블클릭하면 그 로블록스 창이 앞으로 나와요.";

        Controls.AddRange(new Control[] { l1, size, l2, apply, release, auto, startup, l3, fps, saveFps, list, total, status });
        ResumeLayout(false);

        timer.Interval = 2000;
        timer.Tick += delegate { RefreshView(); };

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("열기", null, delegate { ShowWindow(); });
        menu.Items.Add("적용", null, delegate { ApplyAll(); });
        menu.Items.Add("적용 풀기", null, delegate { ReleaseAll(); });
        menu.Items.Add("종료", null, delegate { Close(); });
        using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")) Icon = new Icon(s);
        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        tray.Text = Text;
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
                status.Text = size.Value.ToString("0.0") + "GB 자동 적용 중이에요. 켜진 창에는 1분 뒤 걸려요. 바로 걸려면 '적용'을 누르세요.";
        }
        UpdateAutoText();
        auto.CheckedChanged += delegate { Settings.Set("Auto", auto.Checked ? 1 : 0); };
        startup.CheckedChanged += delegate
        {
            try
            {
                Settings.StartsWithWindows = startup.Checked;
                status.Text = startup.Checked ? "컴퓨터를 켜면 트레이에서 자동으로 실행돼요." : "자동 실행을 껐어요.";
            }
            catch (Exception e) { status.Text = "자동 실행을 바꾸지 못했어요: " + e.Message; }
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
        return error == 5 ? "접근이 거부됐어요" : "오류 코드 " + error;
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
            status.Text = "프레임 설정을 읽지 못했어요: " + e.Message;
        }
    }

    void SaveFps()
    {
        if (FindWindows().Count > 0)
        {
            status.Text = "로블록스를 모두 끈 뒤 프레임을 저장하세요. (켜져 있으면 덮어써질 수 있어요)";
            return;
        }
        try
        {
            FrameCap.Write(FrameCap.DefaultPath(), (int)fps.SelectedItem);
            status.Text = "최대 " + fps.SelectedItem + "프레임으로 저장했어요. 로블록스를 켜면 적용돼요.";
        }
        catch (Exception e)
        {
            status.Text = "프레임을 저장하지 못했어요: " + e.Message;
        }
    }

    void UpdateAutoText()
    {
        auto.Text = "새로 켠 로블록스에도 자동 적용 ("
            + (activeLimit > 0 ? (activeLimit / GB).ToString("0.0") + "GB, " : "") + "켜고 1분 뒤)";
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
                ? "켜진 로블록스가 없어요. 켜면 1분 뒤 자동으로 걸게요."
                : "켜진 로블록스가 없어요.";
        else if (picked == 0)
            status.Text = "체크한 창이 없어요. 목록에서 창을 체크하세요.";
        else if (ok == picked)
            status.Text = "창 " + ok + "개: " + (on ? size.Value.ToString("0.0") + "GB 제한을 걸었어요." : "제한을 풀었어요.");
        else
            status.Text = "창 " + picked + "개 중 " + ok + "개만 성공했어요. " + Describe(lastError);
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
                    status.Text = e == 0 ? "새로 켠 창에 제한을 걸었어요." : "새로 켠 창에 걸지 못했어요. " + Describe(e);
                    limit = Native.GetLimit(pid);
                }
            }

            SetCell(r, 0, (r + 1) + "번 (" + pid + ")");
            SetCell(r, 1, (windows[pid] / GB).ToString("0.00") + " GB");
            SetCell(r, 2, limit < 0 ? "확인 불가" : limit == 0 ? "없음" : (limit / GB).ToString("0.0") + " GB");
        }

        Native.MemoryStatus m = new Native.MemoryStatus();
        if (Native.GlobalMemoryStatusEx(m))
            total.Text = "PC 전체 램: " + ((m.TotalPhys - m.AvailPhys) / GB).ToString("0.0") + " / "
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
