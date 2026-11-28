using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace FFTodo
{
    public interface IPluginHost
    {
        void ApplyOverlay();
        void ResetOverlayPosition();
        void TestFateAlert();
        void TestForlornAlert();
    }

    /// <summary>ACT 플러그인 탭에 표시되는 설정/편집 화면. (일반 WinForms 라서 한글 입력 가능)</summary>
    public class SettingsControl : UserControl
    {
        private readonly Store store;
        private readonly FateWatcher fate;
        private readonly IPluginHost host;

        // 작업용 사본
        private TodoLists working;
        private Dictionary<string, int> loadedCounts;
        private readonly Dictionary<string, int> pendingCounts = new Dictionary<string, int>();
        private bool dirtyGuard;

        // 기본 할일
        private TaskListEditor edDaily, edWeekly;

        // 그룹
        private ListBox lbGroups;
        private Panel groupPanel;
        private TextBox txtTitle, txtUrl;
        private CheckBox chkNoDate;
        private DateTimePicker dtStart, dtEnd;
        private TaskListEditor edGDaily, edGWeekly, edGOnce;
        private CounterEditor edCounters;
        private TodoGroup current;

        private Label lblStatus;

        // 돌발임무 상태
        private Label lblFateStatus;

        public SettingsControl(Store store, FateWatcher fate, IPluginHost host)
        {
            this.store = store; this.fate = fate; this.host = host;
            Font = new Font("Malgun Gothic", 9f);
            Dock = DockStyle.Fill;

            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 5) };
            tabs.TabPages.Add(BuildBasicPage());
            tabs.TabPages.Add(BuildGroupPage());
            tabs.TabPages.Add(BuildOverlayPage());
            tabs.TabPages.Add(BuildFatePage());
            alarmTab = new TabPage("알람 / 타이머") { Padding = new Padding(8) };
            tabs.TabPages.Add(alarmTab);
            tabs.TabPages.Add(BuildBackupPage());
            updatePage = new TabPage("업데이트") { Padding = new Padding(12) };
            tabs.TabPages.Add(updatePage);
            tabs.TabPages.Add(BuildHelpPage());

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6, 6, 6, 0), BackColor = Color.FromArgb(240, 240, 240) };
            var btnSave = new Button { Text = "저장", AutoSize = true, Height = 28, BackColor = Color.FromArgb(60, 140, 60), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font(Font, FontStyle.Bold) };
            btnSave.Click += (s, e) => SaveTodo();
            var btnRevert = new Button { Text = "↺ 되돌리기", AutoSize = true, Height = 28 };
            btnRevert.Click += (s, e) => { LoadWorking(); SetStatus("저장된 내용으로 되돌렸습니다."); };
            lblStatus = new Label { AutoSize = true, Padding = new Padding(10, 7, 0, 0), ForeColor = Color.DimGray, Text = "할일 목록 · 커스텀 그룹 · 알람은 [저장]을 눌러야 반영됩니다. (오버레이·알림 설정은 즉시 반영)" };
            bottom.Controls.Add(btnSave); bottom.Controls.Add(btnRevert); bottom.Controls.Add(lblStatus);

            Controls.Add(tabs);
            Controls.Add(bottom);

            fate.Changed += UpdateFateStatus;
            store.StructureChanged += () => { LoadWorking(); SetStatus("오버레이에서 그룹이 삭제되어 편집 내용을 다시 불러왔습니다."); };
            LoadWorking();
            UpdateFateStatus();
        }

        private void SetStatus(string s) { lblStatus.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + s; }

        // ======================================================================
        //  작업 사본 로드/저장
        // ======================================================================
        public void LoadWorking()
        {
            working = Util.Clone(store.Cfg.Todo);
            loadedCounts = new Dictionary<string, int>(store.Cfg.State.Counts);
            pendingCounts.Clear();
            edDaily.SetItems(working.Daily);
            edWeekly.SetItems(working.Weekly);
            current = null;
            RefreshGroupList(0);
            alarmPage?.LoadFrom(store.Cfg.Alarms);
        }

        // ---------- 알람 ----------
        private TabPage alarmTab;
        private AlarmSettingsPage alarmPage;
        private AlarmEngine alarmEngine;

        public void AttachAlarms(AlarmEngine engine)
        {
            alarmEngine = engine;
            alarmPage = new AlarmSettingsPage(store);
            alarmTab.Controls.Add(alarmPage);
            alarmPage.LoadFrom(store.Cfg.Alarms);
        }

        private void SaveTodo()
        {
            CommitGroup();
            working.Daily = edDaily.GetItems();
            working.Weekly = edWeekly.GetItems();
            foreach (var g in working.Groups)
                if (string.IsNullOrWhiteSpace(g.Title)) g.Title = "새 그룹";

            store.Cfg.Todo = Util.Clone(working);
            if (alarmPage != null) store.Cfg.Alarms = alarmPage.GetAll();
            foreach (var kv in pendingCounts) store.Cfg.State.Counts[kv.Key] = kv.Value;
            store.PruneState();
            store.Save();
            store.RaiseChanged();
            alarmEngine?.OnDefsChanged();

            loadedCounts = new Dictionary<string, int>(store.Cfg.State.Counts);
            pendingCounts.Clear();
            int sel = lbGroups.SelectedIndex;
            current = null;
            RefreshGroupList(sel);
            SetStatus("저장되었습니다.");
        }

        // ======================================================================
        //  탭: 기본 할일
        // ======================================================================
        private TabPage BuildBasicPage()
        {
            var page = new TabPage("기본 할일") { Padding = new Padding(8) };
            var tl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            tl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            tl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            edDaily = new TaskListEditor { Dock = DockStyle.Fill };
            edWeekly = new TaskListEditor { Dock = DockStyle.Fill };
            var g1 = new GroupBox { Text = "☀ 일일 (매일 00:00 리셋)", Dock = DockStyle.Fill, Padding = new Padding(6) };
            var g2 = new GroupBox { Text = "▦ 주간 (매주 화요일 17:00 리셋)", Dock = DockStyle.Fill, Padding = new Padding(6) };
            g1.Controls.Add(edDaily); g2.Controls.Add(edWeekly);
            tl.Controls.Add(g1, 0, 0); tl.Controls.Add(g2, 1, 0);
            page.Controls.Add(tl);
            return page;
        }

        // ======================================================================
        //  탭: 커스텀 그룹
        // ======================================================================
        private class GroupItem
        {
            public TodoGroup G;
            public override string ToString()
            {
                string t = string.IsNullOrWhiteSpace(G.Title) ? "(이름 없음)" : G.Title;
                switch (Util.GetPhase(G, DateTime.Now))
                {
                    case GroupPhase.Permanent: return "[상시] " + t;
                    case GroupPhase.Expired: return "[만료] " + t;
                    case GroupPhase.Hidden: return "[예정] " + t;
                    default: return "[" + Util.DdayString(G, DateTime.Now) + "] " + t;
                }
            }
        }

        private TabPage BuildGroupPage()
        {
            var page = new TabPage("커스텀 그룹 / 이벤트") { Padding = new Padding(8) };
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            page.Controls.Add(split);
            split.Panel1MinSize = 230; split.HandleCreated += (s, e) => { try { split.SplitterDistance = 250; } catch { } };

            // 왼쪽: 그룹 목록
            lbGroups = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            lbGroups.SelectedIndexChanged += (s, e) =>
            {
                if (dirtyGuard) return;
                CommitGroup();
                LoadGroup((lbGroups.SelectedItem as GroupItem)?.G);
            };
            var lbar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 64, ColumnCount = 2, RowCount = 2, Padding = new Padding(0, 4, 0, 0) };
            lbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            lbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            lbar.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            lbar.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            Button LB(string t, EventHandler h) { var b = TaskListEditor.MkBtn(t, h, 10); b.AutoSize = false; b.Dock = DockStyle.Fill; b.Margin = new Padding(1); return b; }
            lbar.Controls.Add(LB("+ 새 그룹", (s, e) => AddGroup()), 0, 0);
            lbar.Controls.Add(LB("✕ 삭제", (s, e) => DeleteGroup()), 1, 0);
            lbar.Controls.Add(LB("▲ 위로", (s, e) => MoveGroup(-1)), 0, 1);
            lbar.Controls.Add(LB("▼ 아래로", (s, e) => MoveGroup(1)), 1, 1);
            split.Panel1.Controls.Add(lbGroups);
            split.Panel1.Controls.Add(lbar);

            // 오른쪽: 그룹 편집
            groupPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 0, 0) };
            split.Panel2.Controls.Add(groupPanel);

            var top = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            txtTitle = new TextBox { Dock = DockStyle.Fill };
            txtTitle.TextChanged += (s, e) => { if (current != null && !dirtyGuard) { current.Title = txtTitle.Text; RefreshCurrentItemText(); } };
            top.Controls.Add(new Label { Text = "그룹 이름", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 0);
            top.Controls.Add(txtTitle, 1, 0);

            var dateRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
            chkNoDate = new CheckBox { Text = "기간 없음 (상시)", AutoSize = true, Margin = new Padding(0, 5, 12, 0) };
            dtStart = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110 };
            dtEnd = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110 };
            var tilde = new Label { Text = "~", AutoSize = true, Margin = new Padding(4, 6, 4, 0) };
            chkNoDate.CheckedChanged += (s, e) =>
            {
                dtStart.Enabled = dtEnd.Enabled = !chkNoDate.Checked;
                if (current != null && !dirtyGuard) { current.NoDate = chkNoDate.Checked; RefreshCurrentItemText(); }
            };
            dtStart.ValueChanged += (s, e) => { if (current != null && !dirtyGuard) { current.Start = Util.FormatDate(dtStart.Value); RefreshCurrentItemText(); } };
            dtEnd.ValueChanged += (s, e) => { if (current != null && !dirtyGuard) { current.End = Util.FormatDate(dtEnd.Value); RefreshCurrentItemText(); } };
            dateRow.Controls.AddRange(new Control[] { chkNoDate, dtStart, tilde, dtEnd });
            top.Controls.Add(new Label { Text = "기간", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 1);
            top.Controls.Add(dateRow, 1, 1);

            var urlRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0) };
            urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            txtUrl = new TextBox { Dock = DockStyle.Fill };
            txtUrl.TextChanged += (s, e) => { if (current != null && !dirtyGuard) current.Url = txtUrl.Text.Trim(); };
            var btnOpen = TaskListEditor.MkBtn("열어보기", (s, e) =>
            {
                var u = txtUrl.Text.Trim();
                if (u.Length == 0) return;
                if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
                try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
            });
            urlRow.Controls.Add(txtUrl, 0, 0); urlRow.Controls.Add(btnOpen, 1, 0);
            top.Controls.Add(new Label { Text = "링크 URL", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, 2);
            top.Controls.Add(urlRow, 1, 2);
            top.Controls.Add(new Label
            {
                Text = "※ 링크만 넣고 할일이 없는 '상시' 그룹을 만들면 자주 가는 사이트 바로가기로 쓸 수 있습니다.",
                AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 2, 0, 6)
            }, 1, 3);

            var inner = new TabControl { Dock = DockStyle.Fill };
            edGDaily = new TaskListEditor { Dock = DockStyle.Fill };
            edGWeekly = new TaskListEditor { Dock = DockStyle.Fill };
            edGOnce = new TaskListEditor { Dock = DockStyle.Fill };
            edCounters = new CounterEditor { Dock = DockStyle.Fill };
            inner.TabPages.Add(Wrap("① 일일", edGDaily));
            inner.TabPages.Add(Wrap("② 주간", edGWeekly));
            inner.TabPages.Add(Wrap("③ 상시/목표", edGOnce));
            inner.TabPages.Add(Wrap("④ 수치 카운터", edCounters));

            groupPanel.Controls.Add(inner);
            groupPanel.Controls.Add(top);
            return page;
        }

        private static TabPage Wrap(string title, Control c)
        {
            var p = new TabPage(title) { Padding = new Padding(4) };
            p.Controls.Add(c);
            return p;
        }

        private void RefreshGroupList(int selectIndex)
        {
            dirtyGuard = true;
            lbGroups.BeginUpdate();
            lbGroups.Items.Clear();
            foreach (var g in working.Groups) lbGroups.Items.Add(new GroupItem { G = g });
            lbGroups.EndUpdate();
            dirtyGuard = false;
            if (working.Groups.Count == 0) { LoadGroup(null); return; }
            selectIndex = Math.Max(0, Math.Min(selectIndex, working.Groups.Count - 1));
            lbGroups.SelectedIndex = -1;
            lbGroups.SelectedIndex = selectIndex;
        }

        private void RefreshCurrentItemText()
        {
            int i = lbGroups.SelectedIndex;
            if (i < 0) return;
            dirtyGuard = true;
            lbGroups.Items[i] = lbGroups.Items[i];
            dirtyGuard = false;
        }

        private void LoadGroup(TodoGroup g)
        {
            dirtyGuard = true;
            current = g;
            groupPanel.Enabled = g != null;
            if (g == null)
            {
                txtTitle.Text = ""; txtUrl.Text = ""; chkNoDate.Checked = false;
                edGDaily.SetItems(null); edGWeekly.SetItems(null); edGOnce.SetItems(null);
                edCounters.SetItems(Enumerable.Empty<CounterDef>(), c => 0);
                dirtyGuard = false;
                return;
            }
            txtTitle.Text = g.Title;
            txtUrl.Text = g.Url;
            chkNoDate.Checked = g.NoDate;
            dtStart.Enabled = dtEnd.Enabled = !g.NoDate;
            dtStart.Value = Util.TryParseDate(g.Start, out var s) ? s : DateTime.Today;
            dtEnd.Value = Util.TryParseDate(g.End, out var e) ? e : DateTime.Today;
            if (!g.NoDate) { g.Start = Util.FormatDate(dtStart.Value); g.End = Util.FormatDate(dtEnd.Value); }
            edGDaily.SetItems(g.Daily);
            edGWeekly.SetItems(g.Weekly);
            edGOnce.SetItems(g.Once);
            edCounters.SetItems(g.Counters, c => CountFor(g.Id, c.Id));
            dirtyGuard = false;
        }

        private int CountFor(string gid, string cid)
        {
            var k = Keys.Counter(gid, cid);
            if (pendingCounts.TryGetValue(k, out int p)) return p;
            return store.GetCount(k);
        }

        private void CommitGroup()
        {
            var g = current;
            if (g == null) return;
            g.Title = txtTitle.Text.Trim();
            g.Url = txtUrl.Text.Trim();
            g.NoDate = chkNoDate.Checked;
            g.Start = Util.FormatDate(dtStart.Value);
            g.End = Util.FormatDate(dtEnd.Value);
            g.Daily = edGDaily.GetItems();
            g.Weekly = edGWeekly.GetItems();
            g.Once = edGOnce.GetItems();
            var cs = edCounters.GetItems();
            g.Counters = cs.Select(x => x.def).ToList();
            foreach (var (def, cur) in cs)
            {
                var k = Keys.Counter(g.Id, def.Id);
                int before = loadedCounts.TryGetValue(k, out int v) ? v : 0;
                if (cur != before || pendingCounts.ContainsKey(k)) pendingCounts[k] = cur;
            }
        }

        private void AddGroup()
        {
            CommitGroup();
            var today = Util.FormatDate(DateTime.Today);
            var g = new TodoGroup { Title = "새 그룹", Start = today, End = Util.FormatDate(DateTime.Today.AddDays(14)) };
            working.Groups.Add(g);
            current = null;
            RefreshGroupList(working.Groups.Count - 1);
            txtTitle.Focus(); txtTitle.SelectAll();
        }

        private void DeleteGroup()
        {
            int i = lbGroups.SelectedIndex;
            if (i < 0) return;
            var g = working.Groups[i];
            if (MessageBox.Show(this, "'" + g.Title + "' 그룹을 삭제하시겠습니까?\n(저장을 눌러야 최종 반영됩니다)", "FF Todo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            current = null;
            working.Groups.RemoveAt(i);
            RefreshGroupList(i);
        }

        private void MoveGroup(int dir)
        {
            int i = lbGroups.SelectedIndex, j = i + dir;
            if (i < 0 || j < 0 || j >= working.Groups.Count) return;
            CommitGroup();
            var g = working.Groups[i];
            working.Groups.RemoveAt(i);
            working.Groups.Insert(j, g);
            current = null;
            RefreshGroupList(j);
        }

        // ======================================================================
        //  탭: 오버레이 표시
        // ======================================================================
        private TabPage BuildOverlayPage()
        {
            var page = new TabPage("오버레이 표시") { Padding = new Padding(12), AutoScroll = true };
            var o = store.Cfg.Overlay;
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };

            void Changed() { store.Save(); host.ApplyOverlay(); }

            var chkVisible = new CheckBox { Text = "게임 위에 할일 오버레이 창 표시", AutoSize = true, Checked = o.Visible };
            chkVisible.CheckedChanged += (s, e) => { o.Visible = chkVisible.Checked; Changed(); };
            var chkFocus = new CheckBox { Text = "게임 창이 활성화되어 있을 때만 표시 (다른 창으로 전환하면 자동 숨김, ACT 창은 예외)", AutoSize = true, Checked = o.HideWhenGameInactive };
            chkFocus.CheckedChanged += (s, e) => { o.HideWhenGameInactive = chkFocus.Checked; Changed(); };
            var chkLock = new CheckBox { Text = "오버레이 위치/크기 잠금", AutoSize = true, Checked = o.Locked };
            chkLock.CheckedChanged += (s, e) => { o.Locked = chkLock.Checked; Changed(); };

            var opRow = Row("투명도");
            var tbOp = new TrackBar { Minimum = 10, Maximum = 100, TickFrequency = 10, Width = 220, Value = (int)Math.Round(o.Opacity * 100) };
            var lblOp = new Label { AutoSize = true, Text = tbOp.Value + "%", Margin = new Padding(4, 8, 0, 0) };
            tbOp.ValueChanged += (s, e) => { o.Opacity = tbOp.Value / 100.0; lblOp.Text = tbOp.Value + "%"; Changed(); };
            opRow.Controls.Add(tbOp); opRow.Controls.Add(lblOp);

            var fsRow = Row("글자 크기");
            var nudFont = new NumericUpDown { Minimum = 7, Maximum = 20, DecimalPlaces = 1, Increment = 0.5m, Value = (decimal)o.FontSize, Width = 70 };
            nudFont.ValueChanged += (s, e) => { o.FontSize = (float)nudFont.Value; Changed(); };
            fsRow.Controls.Add(nudFont);

            var chkProg = new CheckBox { Text = "카운터 진행바와 퍼센트 표시", AutoSize = true, Checked = o.ShowProgress };
            chkProg.CheckedChanged += (s, e) => { o.ShowProgress = chkProg.Checked; Changed(); };
            var chkEt = new CheckBox { Text = "오버레이 상단에 에오르제아 시간(ET) 표시", AutoSize = true, Checked = o.ShowEt };
            chkEt.CheckedChanged += (s, e) => { o.ShowEt = chkEt.Checked; Changed(); };
            var chkAnim = new CheckBox { Text = "접기/펴기 애니메이션 효과", AutoSize = true, Checked = o.Animation };
            chkAnim.CheckedChanged += (s, e) => { o.Animation = chkAnim.Checked; Changed(); };

            var afRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var chkAF = new CheckBox { Text = "자동 접기 사용: 마우스가 벗어나고", AutoSize = true, Checked = o.AutoFold, Margin = new Padding(3, 5, 3, 0) };
            var nudAF = new NumericUpDown { Minimum = 1, Maximum = 600, Value = Math.Max(1, o.AutoFoldSec), Width = 60 };
            chkAF.CheckedChanged += (s, e) => { o.AutoFold = chkAF.Checked; Changed(); };
            nudAF.ValueChanged += (s, e) => { o.AutoFoldSec = (int)nudAF.Value; Changed(); };
            afRow.Controls.Add(chkAF); afRow.Controls.Add(nudAF); afRow.Controls.Add(new Label { Text = "초 후 접기", AutoSize = true, Margin = new Padding(3, 6, 0, 0) });

            var iconRow = Row("접기 아이콘 이미지");
            var txtIcon = new TextBox { Width = 320, Text = o.IconPath.StartsWith("data:") ? "(Base64 이미지)" : o.IconPath, ReadOnly = true };
            var btnIcon = TaskListEditor.MkBtn("찾아보기...", (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "이미지|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|모든 파일|*.*" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) { o.IconPath = ofd.FileName; txtIcon.Text = ofd.FileName; Changed(); }
            });
            var btnIconClear = TaskListEditor.MkBtn("기본값", (s, e) => { o.IconPath = ""; txtIcon.Text = ""; Changed(); });
            iconRow.Controls.Add(txtIcon); iconRow.Controls.Add(btnIcon); iconRow.Controls.Add(btnIconClear);

            var isRow = Row("접기 아이콘 크기");
            var nudIcon = new NumericUpDown { Minimum = 20, Maximum = 128, Value = Math.Max(20, Math.Min(128, o.IconSize)), Width = 60 };
            nudIcon.ValueChanged += (s, e) => { o.IconSize = (int)nudIcon.Value; Changed(); };
            isRow.Controls.Add(nudIcon); isRow.Controls.Add(new Label { Text = "px  (PNG 의 투명한 부분은 그대로 투명하게 표시됩니다)", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });

            var btnReset = TaskListEditor.MkBtn("오버레이 위치/크기 초기화", (s, e) => host.ResetOverlayPosition());

            var note = new Label
            {
                AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(640, 0), Margin = new Padding(3, 14, 3, 0),
                Text = "· 오버레이 조작: 빈 곳(상단/하단) 드래그 = 이동, 오른쪽 아래 모서리 드래그 = 크기 조절, 마우스 휠 = 스크롤\n" +
                       "· 상단 노란 슬라이더로도 투명도를 바로 조절할 수 있습니다.\n" +
                       "· 오버레이를 클릭해도 게임 창의 포커스를 빼앗지 않습니다.\n" +
                       "· 게임이 '전체 화면' 모드면 오버레이가 보이지 않습니다. '테두리 없는 창 모드'를 사용하세요."
            };

            flow.Controls.AddRange(new Control[] { chkVisible, chkFocus, chkLock, opRow, fsRow, chkProg, chkEt, chkAnim, afRow, iconRow, isRow, btnReset, note });
            foreach (Control c in flow.Controls) c.Margin = new Padding(c.Margin.Left, c.Margin.Top + 4, c.Margin.Right, c.Margin.Bottom);
            page.Controls.Add(flow);
            return page;
        }

        private static FlowLayoutPanel Row(string label)
        {
            var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            r.Controls.Add(new Label { Text = label, AutoSize = true, Width = 120, Margin = new Padding(3, 7, 8, 0) });
            return r;
        }

        // ======================================================================
        //  탭: 돌발임무 알림
        // ======================================================================
        private TabPage BuildFatePage()
        {
            var page = new TabPage("돌발임무 알림") { Padding = new Padding(12) };
            var f = store.Cfg.Fate;
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            void Changed() { store.Save(); host.ApplyOverlay(); }

            var chkEn = new CheckBox { Text = "현재 지역에 돌발임무가 새로 뜨면 알림", AutoSize = true, Checked = f.Enabled, Font = new Font(Font, FontStyle.Bold) };
            chkEn.CheckedChanged += (s, e) => { f.Enabled = chkEn.Checked; Changed(); };

            var chkChime = new CheckBox { Text = "기본 알림음 (띵-동) 사용", AutoSize = true, Checked = f.Chime };
            chkChime.CheckedChanged += (s, e) => { f.Chime = chkChime.Checked; Changed(); };

            var wavRow = Row("사용자 소리 파일");
            var txtWav = new TextBox { Width = 320, Text = f.WavPath, ReadOnly = true };
            var btnWav = TaskListEditor.MkBtn("찾아보기...", (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "소리 파일|*.wav;*.mp3;*.wma;*.m4a|모든 파일|*.*" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) { f.WavPath = ofd.FileName; txtWav.Text = ofd.FileName; Changed(); }
            });
            var btnWavClear = TaskListEditor.MkBtn("지우기", (s, e) => { f.WavPath = ""; txtWav.Text = ""; Changed(); });
            wavRow.Controls.Add(txtWav); wavRow.Controls.Add(btnWav); wavRow.Controls.Add(btnWavClear);
            var wavNote = new Label { AutoSize = true, ForeColor = Color.DimGray, Text = "      (WAV/MP3 파일을 지정하면 기본 알림음 대신 재생됩니다)" };

            var volRow = Row("알림음 볼륨");
            var tbVol = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 220, Value = Math.Max(0, Math.Min(100, f.Volume)) };
            var lblVol = new Label { AutoSize = true, Text = tbVol.Value + "%", Margin = new Padding(4, 8, 0, 0) };
            tbVol.ValueChanged += (s, e) => { f.Volume = tbVol.Value; lblVol.Text = tbVol.Value + "%"; store.Save(); };
            volRow.Controls.Add(tbVol); volRow.Controls.Add(lblVol);

            var ttsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var chkTts = new CheckBox { Text = "TTS 음성으로 읽기:", AutoSize = true, Checked = f.UseTts, Margin = new Padding(3, 5, 6, 0) };
            var txtTts = new TextBox { Width = 160, Text = f.TtsText };
            var chkTtsName = new CheckBox { Text = "돌발 이름도 함께 읽기", AutoSize = true, Checked = f.TtsReadName, Margin = new Padding(10, 5, 0, 0) };
            chkTts.CheckedChanged += (s, e) => { f.UseTts = chkTts.Checked; Changed(); };
            txtTts.TextChanged += (s, e) => { f.TtsText = txtTts.Text; store.Save(); };
            chkTtsName.CheckedChanged += (s, e) => { f.TtsReadName = chkTtsName.Checked; store.Save(); };
            ttsRow.Controls.Add(chkTts); ttsRow.Controls.Add(txtTts); ttsRow.Controls.Add(chkTtsName);

            var ttsVolRow = Row("TTS 볼륨");
            var tbTts = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 220, Value = Math.Max(0, Math.Min(100, f.TtsVolume)) };
            var lblTts = new Label { AutoSize = true, Text = tbTts.Value + "%", Margin = new Padding(4, 8, 0, 0) };
            tbTts.ValueChanged += (s, e) => { f.TtsVolume = tbTts.Value; lblTts.Text = tbTts.Value + "%"; store.Save(); };
            ttsVolRow.Controls.Add(tbTts); ttsVolRow.Controls.Add(lblTts);

            var cdRow = Row("연속 알림 방지");
            var nudCd = new NumericUpDown { Minimum = 0, Maximum = 300, Value = Math.Max(0, Math.Min(300, f.CooldownSec)), Width = 60 };
            nudCd.ValueChanged += (s, e) => { f.CooldownSec = (int)nudCd.Value; store.Save(); };
            cdRow.Controls.Add(nudCd); cdRow.Controls.Add(new Label { Text = "초 이내에 여러 개가 뜨면 한 번만 알림 (0 = 매번)", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });

            var chkShow = new CheckBox { Text = "오버레이에 진행중인 돌발임무 목록/진행도 표시", AutoSize = true, Checked = f.ShowInOverlay };
            chkShow.CheckedChanged += (s, e) => { f.ShowInOverlay = chkShow.Checked; Changed(); };

            var testRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            testRow.Controls.Add(TaskListEditor.MkBtn("♪ 돌발 알림 테스트", (s, e) => host.TestFateAlert()));
            testRow.Controls.Add(TaskListEditor.MkBtn("★ 희망 잃은 소녀 알림 테스트", (s, e) => host.TestForlornAlert()));
            var btnTest = testRow;

            // 희망 잃은 소녀
            var fgrp = new GroupBox { Text = "★ 희망 잃은 소녀 (돌발 추가 보상 몬스터)", Width = 680, Height = 175 };
            var fflow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var chkFl = new CheckBox { Text = "'희망 잃은 소녀'가 나타나면 알림 (연속 알림 방지와 상관없이 항상 울림)", AutoSize = true, Checked = f.ForlornEnabled };
            chkFl.CheckedChanged += (s, e) => { f.ForlornEnabled = chkFl.Checked; store.Save(); };
            var flWav = Row("전용 소리 파일");
            var txtFlWav = new TextBox { Width = 300, Text = f.ForlornWavPath, ReadOnly = true };
            flWav.Controls.Add(txtFlWav);
            flWav.Controls.Add(TaskListEditor.MkBtn("찾아보기...", (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "소리 파일|*.wav;*.mp3;*.wma;*.m4a|모든 파일|*.*" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) { f.ForlornWavPath = ofd.FileName; txtFlWav.Text = ofd.FileName; store.Save(); }
            }));
            flWav.Controls.Add(TaskListEditor.MkBtn("지우기", (s, e) => { f.ForlornWavPath = ""; txtFlWav.Text = ""; store.Save(); }));
            var flTts = Row("TTS 문구");
            var txtFlTts = new TextBox { Width = 200, Text = f.ForlornTtsText };
            txtFlTts.TextChanged += (s, e) => { f.ForlornTtsText = txtFlTts.Text; store.Save(); };
            flTts.Controls.Add(txtFlTts);
            flTts.Controls.Add(new Label { Text = "(TTS 사용 시 · 소리 파일이 없으면 알림음 2회)", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(4, 6, 0, 0) });
            var flVol = Row("알림음 볼륨");
            var tbFlVol = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 220, Value = Math.Max(0, Math.Min(100, f.ForlornVolume)) };
            var lblFlVol = new Label { AutoSize = true, Text = tbFlVol.Value + "%", Margin = new Padding(4, 8, 0, 0) };
            tbFlVol.ValueChanged += (s, e) => { f.ForlornVolume = tbFlVol.Value; lblFlVol.Text = tbFlVol.Value + "%"; store.Save(); };
            flVol.Controls.Add(tbFlVol); flVol.Controls.Add(lblFlVol);
            flVol.Controls.Add(new Label { Text = "(돌발 알림음과 별도)", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(4, 8, 0, 0) });
            fflow.Controls.AddRange(new Control[] { chkFl, flWav, flVol, flTts });
            fgrp.Controls.Add(fflow);

            // 이름 데이터
            var nameRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var lblNames = new Label { AutoSize = true, Margin = new Padding(3, 6, 8, 0), Text = NamesInfo() };
            Button btnNames = null;
            btnNames = TaskListEditor.MkBtn("최신 이름 데이터 받기", (s, e) =>
            {
                btnNames.Enabled = false; lblNames.Text = "받는 중...";
                var th = new System.Threading.Thread(() =>
                {
                    string msg;
                    try { int n = FateNames.Download(); FateNames.Reload(); msg = "완료 (" + n + "개)"; }
                    catch (Exception ex) { msg = "실패: " + ex.Message; }
                    try { BeginInvoke((Action)(() => { btnNames.Enabled = true; lblNames.Text = NamesInfo() + "  — " + msg; host.ApplyOverlay(); })); } catch { }
                }) { IsBackground = true };
                th.Start();
            });
            nameRow.Controls.Add(new Label { Text = "돌발 이름 데이터:", AutoSize = true, Margin = new Padding(3, 6, 4, 0) });
            nameRow.Controls.Add(lblNames); nameRow.Controls.Add(btnNames);

            var grp = new GroupBox { Text = "실시간 상태", Width = 680, Height = 100 };
            lblFateStatus = new Label { Dock = DockStyle.Fill, Padding = new Padding(6) };
            grp.Controls.Add(lblFateStatus);

            var hgrp = new GroupBox { Text = "최근 감지 / 알림 기록 (알림이 안 울렸다면 여기서 원인을 확인할 수 있습니다)", Width = 680, Height = 170 };
            lbHistory = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
            hgrp.Controls.Add(lbHistory);

            var note = new Label
            {
                AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(680, 0), Margin = new Padding(3, 10, 3, 0),
                Text = "※ OverlayPlugin(ngld, 0.19 이상)이 ACT 로그에 남기는 'FateDirector(258)' 정보를 사용합니다. OverlayPlugin 이 켜져 있어야 동작합니다.\n" +
                       "※ 지역에 들어갈 때 이미 진행중인 돌발임무는 알리지 않고, 새로 생긴 것만 알립니다.\n" +
                       "※ 돌발 이름은 한국 클라이언트 데이터(ffxiv-datamining-ko)를 사용합니다. 새 패치 후 이름 대신 번호가 보이면 [최신 이름 데이터 받기]를 누르세요."
            };

            flow.Controls.AddRange(new Control[] { chkEn, chkChime, wavRow, wavNote, volRow, ttsRow, ttsVolRow, cdRow, chkShow, fgrp, btnTest, nameRow, grp, hgrp, note });
            foreach (Control c in flow.Controls) c.Margin = new Padding(c.Margin.Left, c.Margin.Top + 3, c.Margin.Right, c.Margin.Bottom);
            page.Controls.Add(flow);
            return page;
        }

        private ListBox lbHistory;

        private static string NamesInfo() => FateNames.Count + "개 · " + FateNames.SourceInfo;

        private void UpdateFateStatus()
        {
            if (lblFateStatus == null || lblFateStatus.IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)UpdateFateStatus); return; }
            var list = fate.Snapshot();
            var sb = new StringBuilder();
            sb.AppendLine("현재 지역: " + (string.IsNullOrEmpty(fate.Zone) ? "(알 수 없음)" : fate.Zone));
            sb.AppendLine("진행중인 돌발임무: " + list.Count + "개" + (list.Count > 0 ? "  (" + string.Join(", ", list.Select(x => x.Name + " " + x.Progress + "%")) + ")" : ""));
            sb.AppendLine("마지막 이벤트: " + fate.LastEvent);
            sb.Append("이번 실행 중 감지된 새 돌발임무: " + fate.TotalAdds + "회");
            lblFateStatus.Text = sb.ToString();

            if (lbHistory != null && (lbHistory.Items.Count != fate.History.Count || (fate.History.Count > 0 && (string)lbHistory.Items[0] != fate.History[0])))
            {
                lbHistory.BeginUpdate();
                lbHistory.Items.Clear();
                foreach (var h in fate.History) lbHistory.Items.Add(h);
                lbHistory.EndUpdate();
            }
        }

        // ======================================================================
        //  탭: 백업 / 복원
        // ======================================================================
        private TabPage BuildBackupPage()
        {
            var page = new TabPage("백업 / 복원") { Padding = new Padding(12) };
            var tl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            tl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var exp = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            exp.Controls.Add(new Label { Text = "1. 내보내기", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 6, 12, 0) });
            exp.Controls.Add(TaskListEditor.MkBtn("클립보드로 복사", (s, e) =>
            {
                try { Clipboard.SetText(Backup.Export(store.Cfg)); SetStatus("백업 코드를 클립보드에 복사했습니다."); }
                catch (Exception ex) { MessageBox.Show(this, "복사 실패: " + ex.Message, "FF Todo"); }
            }));
            exp.Controls.Add(TaskListEditor.MkBtn("파일로 저장...", (s, e) =>
            {
                using (var sfd = new SaveFileDialog { Filter = "JSON|*.json", FileName = "FFTodo_backup_" + DateTime.Now.ToString("yyyyMMdd") + ".json" })
                    if (sfd.ShowDialog(this) == DialogResult.OK)
                    {
                        File.WriteAllText(sfd.FileName, Backup.Export(store.Cfg), Encoding.UTF8);
                        SetStatus("백업 파일을 저장했습니다: " + sfd.FileName);
                    }
            }));

            var impLbl = new Label
            {
                AutoSize = true, Margin = new Padding(0, 16, 0, 4),
                Text = "2. 가져오기 — 아래 칸에 백업 코드를 붙여넣고 [가져오기]를 누르세요.\n" +
                       "   ★ 기존 HTML 오버레이(v1.x)의 '데이터 추출' 코드도 그대로 붙여넣으면 변환되어 들어옵니다."
            };
            var txtImport = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
            var imp = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            imp.Controls.Add(TaskListEditor.MkBtn("가져오기 (현재 데이터 교체)", (s, e) => DoImport(txtImport.Text)));
            imp.Controls.Add(TaskListEditor.MkBtn("파일에서 불러오기...", (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "JSON / 텍스트|*.json;*.txt|모든 파일|*.*" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) txtImport.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
            }));
            imp.Controls.Add(new Label { Text = "설정 파일 위치: " + store.FilePath, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(12, 6, 0, 0) });

            tl.Controls.Add(exp, 0, 0);
            tl.Controls.Add(new Label { AutoSize = true }, 0, 1);
            tl.Controls.Add(impLbl, 0, 2);
            tl.Controls.Add(txtImport, 0, 3);
            tl.Controls.Add(imp, 0, 4);
            page.Controls.Add(tl);
            return page;
        }

        private void DoImport(string text)
        {
            Config cfg;
            try { cfg = Backup.Import(text, store.Cfg); }
            catch (Exception ex) { MessageBox.Show(this, "가져오기 실패: " + ex.Message, "FF Todo", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            int groups = cfg.Todo.Groups.Count, items = cfg.Todo.Daily.Count + cfg.Todo.Weekly.Count;
            if (MessageBox.Show(this, $"기본 할일 {items}개, 그룹 {groups}개를 가져옵니다.\n현재 할일 데이터는 모두 교체됩니다. 진행할까요?", "FF Todo",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            try { File.Copy(store.FilePath, store.FilePath + ".before-import", true); } catch { }
            store.Replace(cfg);
            host.ApplyOverlay();
            LoadWorking();
            SetStatus("가져오기 완료! (이전 데이터는 " + Path.GetFileName(store.FilePath) + ".before-import 로 보관)");
        }

        // ======================================================================
        //  탭: 도움말
        // ======================================================================
        // ======================================================================
        //  탭: 업데이트
        // ======================================================================
        private TabPage updatePage;

        public void AttachUpdater(UpdateController up)
        {
            var u = store.Cfg.Update;
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };

            var lblVer = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold), Text = "현재 버전: v" + Updater.Current };
            var chkAuto = new CheckBox { Text = "ACT 시작 시 자동으로 새 버전 확인 (설치는 항상 물어본 뒤 진행)", AutoSize = true, Checked = u.AutoCheck };
            chkAuto.CheckedChanged += (s, e) => { u.AutoCheck = chkAuto.Checked; store.Save(); };

            var btnRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var btnCheck = TaskListEditor.MkBtn("지금 확인", (s, e) => up.Check(true));
            var btnInstall = TaskListEditor.MkBtn("새 버전 설치", (s, e) => up.Install(up.Latest)) ;
            btnInstall.Enabled = false;
            var btnPage = TaskListEditor.MkBtn("릴리스 페이지 열기", (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(Updater.ReleasesPage) { UseShellExecute = true }); } catch { }
            });
            var btnRestart = TaskListEditor.MkBtn("ACT 재시작 (업데이트 적용)", (s, e) => up.RestartAct("ACT 를 재시작해 설치된 FF Todo 업데이트를 적용합니다."));
            btnRestart.Visible = false;
            btnRow.Controls.AddRange(new Control[] { btnCheck, btnInstall, btnRestart, btnPage });

            var lblStatus = new Label { AutoSize = true, ForeColor = Color.DimGray, Text = "" };
            var txtNotes = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 640, Height = 180, BackColor = SystemColors.Window };

            var note = new Label
            {
                AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(660, 0), Margin = new Padding(3, 12, 3, 0),
                Text = "· 업데이트는 " + Updater.ReleasesPage + " 에서만 받습니다.\n" +
                       "· 받은 파일은 릴리스에 함께 올라간 SHA-256 해시, 파일 이름/버전이 모두 맞아야 설치되며, 하나라도 다르면 설치하지 않습니다.\n" +
                       "· 설치 후 ACT 를 다시 시작하면 새 버전이 적용됩니다. 할일 데이터와 설정은 그대로 유지됩니다.\n" +
                       "· '이 버전 건너뛰기'를 했더라도 여기서 [지금 확인] → [새 버전 설치]로 언제든 설치할 수 있습니다."
            };

            void Refresh()
            {
                lblStatus.Text = up.LastStatus;
                bool can = up.Latest != null && Updater.IsNewer(up.Latest) && !up.Installed;
                btnInstall.Enabled = can;
                btnRestart.Visible = up.Installed;
                btnInstall.Text = can ? "v" + up.Latest.Version + " 설치" : "새 버전 설치";
                txtNotes.Text = up.Latest == null ? "" : ("[v" + up.Latest.Version + " 변경 내용]" + Environment.NewLine + (up.Latest.Notes ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
            }
            up.StatusChanged += () => { if (!IsDisposed) Refresh(); };

            flow.Controls.AddRange(new Control[] { lblVer, chkAuto, btnRow, lblStatus, txtNotes, note });
            foreach (Control c in flow.Controls) c.Margin = new Padding(c.Margin.Left, c.Margin.Top + 4, c.Margin.Right, c.Margin.Bottom);
            updatePage.Controls.Add(flow);
            Refresh();
        }

        private TabPage BuildHelpPage()
        {
            var page = new TabPage("도움말") { Padding = new Padding(12) };
            var tb = new TextBox
            {
                Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window, BorderStyle = BorderStyle.None,
                Text = string.Join(Environment.NewLine, new[]
                {
                    "■ FF14 Smart Todo — ACT 플러그인 v" + Updater.Current,
                    "",
                    "1. 기본 할일 관리",
                    "  - 일일: 매일 00:00(한국 시간, 게임 일일 초기화)에 자동 체크 해제",
                    "  - 주간: 매주 화요일 17:00(게임 주간 초기화)에 자동 체크 해제",
                    "  - ACT 를 꺼 둔 사이에 초기화 시각이 지나도, 켜면 바로 해제됩니다.",
                    "",
                    "2. 커스텀 그룹 / 이벤트",
                    "  - [커스텀 그룹] 탭에서 [+ 새 그룹]으로 생성",
                    "  - 기간이 있으면 날짜를, 없으면 '기간 없음(상시)' 체크",
                    "  - 시작일 전에는 숨겨지고, 기간이 끝나면 어둡게 표시 + 제목 옆 [X]로 바로 삭제 가능",
                    "  - 그룹 안에서 일일/주간/상시·목표 할일과 수치 카운터를 나눠서 관리",
                    "  - '체크' 칸을 해제한 항목은 체크박스 없이 텍스트만 표시 (메모용)",
                    "  - 링크 URL 을 넣으면 오버레이에 [WEB ↗] 버튼이 생깁니다.",
                    "",
                    "3. 수치 카운터",
                    "  - 점수 모으기, 횟수 채우기 등에 사용",
                    "  - 버튼 칸에 '10, 100' 입력 → [+10] [+100] 버튼 생성, '-1' 입력 → 차감 버튼",
                    "  - '현재값' 칸을 직접 고치고 저장하면 진행도를 바로 수정할 수 있습니다.",
                    "",
                    "4. 오버레이",
                    "  - 상단 [－] 버튼 = 아이콘으로 접기, 아이콘 클릭 = 펼치기, 아이콘 드래그 = 이동",
                    "  - 자동 접기: 마우스가 벗어나면 설정한 시간 뒤 접힘",
                    "  - [⚙ 목록 수정] 버튼을 누르면 이 설정 화면이 열립니다.",
                    "",
                    "5. 돌발임무 알림",
                    "  - 현재 있는 필드에 새 돌발임무가 생기면 알림음(+TTS)을 재생합니다.",
                    "  - OverlayPlugin 이 활성화되어 있어야 합니다.",
                    "",
                    "6. 기존 HTML 오버레이에서 옮겨오기",
                    "  - 기존 오버레이의 ⚙ 목록 수정 → [데이터 추출]로 코드를 복사",
                    "  - 이 플러그인의 [백업 / 복원] 탭에 붙여넣고 [가져오기]",
                    "  - 옮긴 뒤에는 OverlayPlugin 에서 기존 HTML 오버레이를 꺼 두세요.",
                })
            };
            page.Controls.Add(tb);
            return page;
        }
    }
}



