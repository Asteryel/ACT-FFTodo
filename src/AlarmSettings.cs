using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>설정 화면의 '알람' 탭. 편집 내용은 아래쪽 [저장] 버튼으로 반영된다.</summary>
    public class AlarmSettingsPage : UserControl
    {
        private readonly Store store;
        private List<AlarmDef> working = new List<AlarmDef>();
        private AlarmDef current;
        private bool guard;

        private ListBox lb;
        private Panel editor;
        private TextBox txtName;
        private CheckBox chkEnabled;
        private RadioButton rbClock, rbTimer;
        private RadioButton rbReal, rbEt;
        private Label lblEtNow, lblEveryUnit, lblTimerHint, lblTimeLabel;
        private FlowLayoutPanel rowDays, rowDate;
        private readonly Timer etClock = new Timer { Interval = 1000 };
        private Panel pnlClock, pnlTimer;
        private DateTimePicker dtDate;
        private TimeInput tiTime;
        private RadioButton rbDays, rbOnce;
        private CheckBox[] chkDays;
        private CheckBox chkRepeat;
        private NumericUpDown nudEvery, nudTimes;
        private NumericUpDown nudH, nudM, nudS, nudTimerTimes;
        private CheckBox chkTimerRepeat;
        private ComboBox cbSound;
        private TrackBar tbVol;
        private Label lblVol;
        private NumericUpDown nudPlay;
        private readonly SoundLoop preview = new SoundLoop();
        private string customSound;

        private class SoundItem { public string File, Label; public override string ToString() => Label; }
        private class AlarmItem
        {
            public AlarmDef A;
            public override string ToString() => (A.Enabled ? "" : "[꺼짐] ") + (A.Kind == AlarmDef.KindTimer ? "⏱ " : "⏰ ") + A.Name + "  —  " + AlarmEngine.Describe(A);
        }

        public AlarmSettingsPage(Store store)
        {
            this.store = store;
            Dock = DockStyle.Fill;
            Build();
        }

        // ================= 데이터 =================
        public void LoadFrom(List<AlarmDef> defs)
        {
            working = Util.Clone(defs ?? new List<AlarmDef>());
            current = null;
            RefreshList(0);
        }

        public List<AlarmDef> GetAll()
        {
            Commit();
            foreach (var a in working) if (string.IsNullOrWhiteSpace(a.Name)) a.Name = a.Kind == AlarmDef.KindTimer ? "타이머" : "알람";
            return Util.Clone(working);
        }

        // ================= 화면 구성 =================
        private void Build()
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Panel1MinSize = 280 };
            split.HandleCreated += (s, e) => { try { split.SplitterDistance = 330; } catch { } };
            Controls.Add(split);

            lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            lb.SelectedIndexChanged += (s, e) => { if (guard) return; Commit(); LoadAlarm((lb.SelectedItem as AlarmItem)?.A); };
            var bar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 96, ColumnCount = 2, RowCount = 3, Padding = new Padding(0, 4, 0, 0) };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < 3; i++) bar.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3f));
            Button B(string t, EventHandler h) { var b = TaskListEditor.MkBtn(t, h, 10); b.AutoSize = false; b.Dock = DockStyle.Fill; b.Margin = new Padding(1); return b; }
            bar.Controls.Add(B("+ 시각 알람", (s, e) => Add(AlarmDef.KindClock)), 0, 0);
            bar.Controls.Add(B("+ 타이머", (s, e) => Add(AlarmDef.KindTimer)), 1, 0);
            bar.Controls.Add(B("▲ 위로", (s, e) => MoveAlarm(-1)), 0, 1);
            bar.Controls.Add(B("▼ 아래로", (s, e) => MoveAlarm(1)), 1, 1);
            bar.Controls.Add(B("✕ 삭제", (s, e) => Delete()), 0, 2);
            bar.Controls.Add(B("복제", (s, e) => Duplicate()), 1, 2);
            split.Panel1.Controls.Add(lb);
            split.Panel1.Controls.Add(bar);

            editor = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10, 0, 0, 0) };
            split.Panel2.Controls.Add(editor);
            var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            editor.Controls.Add(flow);

            // 이름 / 사용
            var nameRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            nameRow.Controls.Add(new Label { Text = "이름", AutoSize = true, Margin = new Padding(3, 7, 8, 0) });
            txtName = new TextBox { Width = 260 };
            txtName.TextChanged += (s, e) => { if (Cur()) { current.Name = txtName.Text; RefreshItem(); } };
            chkEnabled = new CheckBox { Text = "사용", AutoSize = true, Margin = new Padding(12, 5, 0, 0) };
            chkEnabled.CheckedChanged += (s, e) => { if (Cur()) { current.Enabled = chkEnabled.Checked; RefreshItem(); } };
            nameRow.Controls.AddRange(new Control[] { txtName, chkEnabled });

            var kindRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            kindRow.Controls.Add(new Label { Text = "종류", AutoSize = true, Margin = new Padding(3, 5, 8, 0) });
            rbClock = new RadioButton { Text = "알람", AutoSize = true };
            rbTimer = new RadioButton { Text = "타이머 (카운트다운)", AutoSize = true, Margin = new Padding(12, 3, 0, 0) };
            rbClock.CheckedChanged += (s, e) => { if (Cur() && rbClock.Checked) { current.Kind = AlarmDef.KindClock; ShowKind(); RefreshItem(); } };
            rbTimer.CheckedChanged += (s, e) => { if (Cur() && rbTimer.Checked) { current.Kind = AlarmDef.KindTimer; ShowKind(); RefreshItem(); } };
            kindRow.Controls.AddRange(new Control[] { rbClock, rbTimer });

            var baseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            baseRow.Controls.Add(new Label { Text = "시간 기준", AutoSize = true, Margin = new Padding(3, 5, 8, 0) });
            rbReal = new RadioButton { Text = "현실 시간", AutoSize = true };
            rbEt = new RadioButton { Text = "에오르제아 시간 (ET)", AutoSize = true, Margin = new Padding(12, 3, 0, 0) };
            rbReal.CheckedChanged += (s, e) => { if (Cur() && rbReal.Checked) { current.UseEt = false; ApplyEtUi(); RefreshItem(); } };
            rbEt.CheckedChanged += (s, e) => { if (Cur() && rbEt.Checked) { current.UseEt = true; ApplyEtUi(); RefreshItem(); } };
            lblEtNow = new Label { AutoSize = true, ForeColor = Color.SteelBlue, Margin = new Padding(16, 5, 0, 0) };
            baseRow.Controls.AddRange(new Control[] { rbReal, rbEt, lblEtNow });
            etClock.Tick += (s, e) => lblEtNow.Text = "지금 ET " + EorzeaTime.Format(DateTime.Now);
            etClock.Start();
            lblEtNow.Text = "지금 ET " + EorzeaTime.Format(DateTime.Now);

            pnlClock = BuildClockPanel();
            pnlTimer = BuildTimerPanel();
            var soundBox = BuildSoundBox();

            var panelRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 18, 3, 3) };
            panelRow.Controls.Add(new Label { Text = "오버레이에", AutoSize = true, Margin = new Padding(3, 6, 6, 0) });
            var nudCount = new NumericUpDown { Minimum = 1, Maximum = 20, Value = Math.Max(1, Math.Min(20, store.Cfg.AlarmPanelCount)), Width = 50 };
            nudCount.ValueChanged += (s, e) => { store.Cfg.AlarmPanelCount = (int)nudCount.Value; store.Save(); store.RaiseChanged(); };
            panelRow.Controls.Add(nudCount);
            panelRow.Controls.Add(new Label { Text = "개까지 표시", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });

            var note = new Label
            {
                AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(560, 0), Margin = new Padding(3, 10, 3, 0),
                Text = "타이머 시작/정지는 오버레이에서 합니다."
            };

            flow.Controls.AddRange(new Control[] { nameRow, kindRow, baseRow, pnlClock, pnlTimer, soundBox, panelRow, note });
            foreach (Control c in flow.Controls) c.Margin = new Padding(c.Margin.Left, c.Margin.Top + 4, c.Margin.Right, c.Margin.Bottom);
            LoadAlarm(null);
        }

        private Panel BuildClockPanel()
        {
            var g = new GroupBox { Text = "시각 알람", Width = 560, Height = 190 };
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            g.Controls.Add(f);

            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            lblTimeLabel = new Label { Text = "시각", AutoSize = true, Margin = new Padding(3, 6, 8, 0) };
            r1.Controls.Add(lblTimeLabel);
            tiTime = new TimeInput { Margin = new Padding(0, 2, 0, 0) };
            tiTime.ValueChanged += (s, e) => { if (Cur()) { var v = tiTime.Value; current.Time = v.Hours.ToString("00") + ":" + v.Minutes.ToString("00"); RefreshItem(); } };
            r1.Controls.Add(tiTime);

            var r2 = rowDays = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            rbDays = new RadioButton { Text = "요일 반복", AutoSize = true, AutoCheck = false, Margin = new Padding(3, 4, 6, 0) };
            r2.Controls.Add(rbDays);
            chkDays = new CheckBox[7];
            int[] order = { 1, 2, 3, 4, 5, 6, 0 }; // 월~일
            foreach (int d in order)
            {
                int day = d;
                var c = new CheckBox { Text = "일월화수목금토"[d].ToString(), AutoSize = true, Margin = new Padding(0, 4, 2, 0) };
                c.CheckedChanged += (s, e) => { if (Cur()) { SetDay(day, c.Checked); RefreshItem(); } };
                chkDays[d] = c;
                r2.Controls.Add(c);
            }
            r2.Controls.Add(MiniBtn("매일", () => SetDays(0, 1, 2, 3, 4, 5, 6)));
            r2.Controls.Add(MiniBtn("평일", () => SetDays(1, 2, 3, 4, 5)));
            r2.Controls.Add(MiniBtn("주말", () => SetDays(0, 6)));

            var r3 = rowDate = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            rbOnce = new RadioButton { Text = "날짜 지정", AutoSize = true, AutoCheck = false, Margin = new Padding(3, 4, 6, 0) };
            dtDate = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110 };
            r3.Controls.AddRange(new Control[] { rbOnce, dtDate });
            rbDays.Click += (s, e) => SetOnce(false);
            rbOnce.Click += (s, e) => SetOnce(true);
            dtDate.Enter += (s, e) => { if (!rbOnce.Checked) SetOnce(true); };
            dtDate.ValueChanged += (s, e) => { if (Cur()) { current.Date = Util.FormatDate(dtDate.Value); RefreshItem(); } };

            var r4 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 8, 3, 0) };
            chkRepeat = new CheckBox { Text = "울린 뒤", AutoSize = true, Margin = new Padding(3, 5, 4, 0) };
            nudEvery = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 30, Width = 60 };
            nudTimes = new NumericUpDown { Minimum = 0, Maximum = 999, Value = 0, Width = 55 };
            chkRepeat.CheckedChanged += (s, e) => { nudEvery.Enabled = nudTimes.Enabled = chkRepeat.Checked; if (Cur()) { current.RepeatEveryMin = chkRepeat.Checked ? (int)nudEvery.Value : 0; RefreshItem(); } };
            nudEvery.ValueChanged += (s, e) => { if (Cur() && chkRepeat.Checked) { current.RepeatEveryMin = (int)nudEvery.Value; RefreshItem(); } };
            nudTimes.ValueChanged += (s, e) => { if (Cur()) { current.RepeatTimes = (int)nudTimes.Value; RefreshItem(); } };
            r4.Controls.Add(chkRepeat); r4.Controls.Add(nudEvery);
            lblEveryUnit = new Label { Text = "분마다 다시 울림,", AutoSize = true, Margin = new Padding(3, 6, 6, 0) };
            r4.Controls.Add(lblEveryUnit);
            r4.Controls.Add(nudTimes);
            r4.Controls.Add(new Label { Text = "회 (0 = 그날 끝까지)", AutoSize = true, Margin = new Padding(3, 6, 0, 0) });

            f.Controls.AddRange(new Control[] { r1, r2, r3, r4 });
            var wrap = new Panel { Width = 564, Height = 194 };
            wrap.Controls.Add(g);
            return wrap;
        }

        private Panel BuildTimerPanel()
        {
            var g = new GroupBox { Text = "타이머", Width = 560, Height = 120 };
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            g.Controls.Add(f);

            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            r1.Controls.Add(new Label { Text = "시간", AutoSize = true, Margin = new Padding(3, 6, 8, 0) });
            nudH = new NumericUpDown { Minimum = 0, Maximum = 99, Width = 50 };
            nudM = new NumericUpDown { Minimum = 0, Maximum = 59, Width = 50 };
            nudS = new NumericUpDown { Minimum = 0, Maximum = 59, Width = 50 };
            EventHandler dur = (s, e) =>
            {
                if (!Cur()) return;
                int sec = (int)nudH.Value * 3600 + (int)nudM.Value * 60 + (int)nudS.Value;
                current.DurationSec = Math.Max(1, sec); RefreshItem(); ApplyEtUi();
            };
            nudH.ValueChanged += dur; nudM.ValueChanged += dur; nudS.ValueChanged += dur;
            r1.Controls.Add(nudH); r1.Controls.Add(new Label { Text = "시간", AutoSize = true, Margin = new Padding(2, 6, 8, 0) });
            r1.Controls.Add(nudM); r1.Controls.Add(new Label { Text = "분", AutoSize = true, Margin = new Padding(2, 6, 8, 0) });
            r1.Controls.Add(nudS); r1.Controls.Add(new Label { Text = "초", AutoSize = true, Margin = new Padding(2, 6, 0, 0) });

            var r2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 8, 3, 0) };
            chkTimerRepeat = new CheckBox { Text = "끝나면 자동으로 다시 시작,", AutoSize = true, Margin = new Padding(3, 5, 4, 0) };
            nudTimerTimes = new NumericUpDown { Minimum = 0, Maximum = 999, Width = 55 };
            chkTimerRepeat.CheckedChanged += (s, e) => { nudTimerTimes.Enabled = chkTimerRepeat.Checked; if (Cur()) { current.TimerRepeat = chkTimerRepeat.Checked; RefreshItem(); } };
            nudTimerTimes.ValueChanged += (s, e) => { if (Cur()) { current.TimerRepeatTimes = (int)nudTimerTimes.Value; RefreshItem(); } };
            r2.Controls.Add(chkTimerRepeat); r2.Controls.Add(nudTimerTimes);
            r2.Controls.Add(new Label { Text = "회 반복 (0 = 멈출 때까지)", AutoSize = true, Margin = new Padding(3, 6, 0, 0) });

            lblTimerHint = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 0, 0) };
            f.Controls.AddRange(new Control[] { r1, r2, lblTimerHint });
            var wrap = new Panel { Width = 564, Height = 124 };
            wrap.Controls.Add(g);
            return wrap;
        }

        private GroupBox BuildSoundBox()
        {
            var g = new GroupBox { Text = "소리", Width = 560, Height = 130 };
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            g.Controls.Add(f);

            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            r1.Controls.Add(new Label { Text = "알람음", AutoSize = true, Margin = new Padding(3, 7, 8, 0) });
            cbSound = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, MaxDropDownItems = 20 };
            foreach (var (file, label) in WinSounds.List()) cbSound.Items.Add(new SoundItem { File = file, Label = label });
            cbSound.SelectedIndexChanged += (s, e) => { if (Cur() && cbSound.SelectedItem is SoundItem si) { current.Sound = si.File; RememberSound(); } };
            r1.Controls.Add(cbSound);
            r1.Controls.Add(TaskListEditor.MkBtn("▶ 미리듣기", (s, e) =>
            {
                var si = cbSound.SelectedItem as SoundItem;
                preview.Start(WinSounds.Resolve(si?.File), tbVol.Value, 1);
            }));
            r1.Controls.Add(TaskListEditor.MkBtn("■ 정지", (s, e) => preview.Stop()));
            r1.Controls.Add(TaskListEditor.MkBtn("파일...", (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "소리 파일|*.wav;*.mp3;*.wma;*.m4a|모든 파일|*.*" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) { SelectSound(ofd.FileName); if (Cur()) { current.Sound = ofd.FileName; RememberSound(); } }
            }));

            var r2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            r2.Controls.Add(new Label { Text = "볼륨", AutoSize = true, Margin = new Padding(3, 8, 8, 0) });
            tbVol = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 200 };
            lblVol = new Label { AutoSize = true, Margin = new Padding(4, 8, 16, 0) };
            tbVol.ValueChanged += (s, e) => { lblVol.Text = tbVol.Value + "%"; if (Cur()) { current.Volume = tbVol.Value; RememberSound(); } };
            r2.Controls.Add(tbVol); r2.Controls.Add(lblVol);
            r2.Controls.Add(new Label { Text = "재생 횟수", AutoSize = true, Margin = new Padding(3, 8, 6, 0) });
            nudPlay = new NumericUpDown { Minimum = 1, Maximum = 50, Width = 50, Margin = new Padding(0, 5, 0, 0) };
            nudPlay.ValueChanged += (s, e) => { if (Cur()) { current.PlayCount = (int)nudPlay.Value; RememberSound(); } };
            r2.Controls.Add(nudPlay);
            r2.Controls.Add(new Label { Text = "번", AutoSize = true, Margin = new Padding(3, 8, 0, 0) });

            f.Controls.AddRange(new Control[] { r1, r2 });
            return g;
        }

        private static Button MiniBtn(string t, Action a)
        {
            var b = new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Height = 22, Margin = new Padding(4, 1, 0, 0), Padding = new Padding(2, 0, 2, 0) };
            b.Click += (s, e) => a();
            return b;
        }

        // ================= 편집 동작 =================
        private bool Cur() => current != null && !guard;

        private void SetDay(int d, bool on)
        {
            current.Days.Remove(d);
            if (on) current.Days.Add(d);
        }

        private void SetDays(params int[] days)
        {
            if (current == null) return;
            guard = true;
            current.Days = days.ToList();
            for (int d = 0; d < 7; d++) chkDays[d].Checked = days.Contains(d);
            rbDays.Checked = true; rbOnce.Checked = false; current.OnceDate = false;
            guard = false;
            UpdateClockEnables();
            RefreshItem();
        }

        /// <summary>다음에 새로 만드는 알람의 기본값으로 기억</summary>
        private void RememberSound()
        {
            store.Cfg.LastAlarmSound = current.Sound;
            store.Cfg.LastAlarmVolume = current.Volume;
            store.Cfg.LastAlarmPlayCount = current.PlayCount;
            store.Save();
        }

        private void SetOnce(bool once)
        {
            rbOnce.Checked = once;
            rbDays.Checked = !once;
            if (Cur())
            {
                current.OnceDate = once;
                if (once) current.Date = Util.FormatDate(dtDate.Value);
                RefreshItem();
            }
            UpdateClockEnables();
        }

        private void UpdateClockEnables()
        {
            bool days = rbDays.Checked;
            foreach (var c in chkDays) c.Enabled = days;
            dtDate.Enabled = !days;
        }

        private void ShowKind()
        {
            bool timer = current != null && current.Kind == AlarmDef.KindTimer;
            pnlClock.Visible = !timer;
            pnlTimer.Visible = timer;
        }

        private void SelectSound(string file)
        {
            foreach (var it in cbSound.Items.OfType<SoundItem>().ToList())
                if (it.File != null && Path(it.File) && it.File == customSound) cbSound.Items.Remove(it);
            var found = cbSound.Items.OfType<SoundItem>().FirstOrDefault(i => string.Equals(i.File, file, StringComparison.OrdinalIgnoreCase));
            if (found == null && !string.IsNullOrEmpty(file))
            {
                found = new SoundItem { File = file, Label = WinSounds.Label(file) };
                cbSound.Items.Add(found);
                customSound = file;
            }
            cbSound.SelectedItem = found;
        }

        private static bool Path(string f) => System.IO.Path.IsPathRooted(f);

        private void LoadAlarm(AlarmDef a)
        {
            guard = true;
            current = a;
            editor.Enabled = a != null;
            if (a == null)
            {
                txtName.Text = ""; chkEnabled.Checked = false;
                pnlClock.Visible = true; pnlTimer.Visible = false;
                guard = false;
                return;
            }
            txtName.Text = a.Name;
            chkEnabled.Checked = a.Enabled;
            rbClock.Checked = a.Kind == AlarmDef.KindClock;
            rbTimer.Checked = a.Kind == AlarmDef.KindTimer;
            rbEt.Checked = a.UseEt; rbReal.Checked = !a.UseEt;

            tiTime.Value = AlarmEngine.TryParseTime(a.Time, out var t) ? t : new TimeSpan(9, 0, 0);
            rbOnce.Checked = a.OnceDate; rbDays.Checked = !a.OnceDate;
            dtDate.Value = Util.TryParseDate(a.Date, out var d) ? d : DateTime.Today;
            for (int i = 0; i < 7; i++) chkDays[i].Checked = a.Days.Contains(i);
            chkRepeat.Checked = a.RepeatEveryMin > 0;
            nudEvery.Value = Math.Max(1, Math.Min(1440, a.RepeatEveryMin > 0 ? a.RepeatEveryMin : 30));
            nudTimes.Value = Math.Max(0, Math.Min(999, a.RepeatTimes));
            nudEvery.Enabled = nudTimes.Enabled = chkRepeat.Checked;

            int sec = Math.Max(1, a.DurationSec);
            nudH.Value = Math.Min(99, sec / 3600); nudM.Value = sec / 60 % 60; nudS.Value = sec % 60;
            chkTimerRepeat.Checked = a.TimerRepeat;
            nudTimerTimes.Value = Math.Max(0, Math.Min(999, a.TimerRepeatTimes));
            nudTimerTimes.Enabled = a.TimerRepeat;

            SelectSound(a.Sound);
            tbVol.Value = Math.Max(0, Math.Min(100, a.Volume)); lblVol.Text = tbVol.Value + "%";
            nudPlay.Value = Math.Max(1, Math.Min(50, a.PlayCount));
            guard = false;
            UpdateClockEnables();
            ShowKind();
            ApplyEtUi();
        }

        /// <summary>ET 기준일 때 요일/날짜 숨김, 단위 문구 변경</summary>
        private void ApplyEtUi()
        {
            bool et = current != null && current.UseEt;
            rowDays.Visible = rowDate.Visible = !et;
            pnlClock.Height = et ? 124 : 194; pnlClock.Controls[0].Height = et ? 120 : 190;
            lblTimeLabel.Text = et ? "ET 시각" : "시각";
            lblEveryUnit.Text = et ? "ET 분마다 다시 울림," : "분마다 다시 울림,";
            if (current != null && current.Kind == AlarmDef.KindTimer)
            {
                var real = TimeSpan.FromTicks(AlarmEngine.RealDurationTicks(current));
                lblTimerHint.Text = et ? "= 현실 " + AlarmEngine.FormatSpan(real, true) : "";
            }
            else lblTimerHint.Text = et ? "" : "";
        }

        /// <summary>현재 편집 중인 알람에 화면 값 반영 (대부분 즉시 반영되므로 이름만 정리)</summary>
        private void Commit()
        {
            if (current == null) return;
            current.Name = txtName.Text.Trim();
        }

        private void RefreshList(int select)
        {
            guard = true;
            lb.BeginUpdate();
            lb.Items.Clear();
            foreach (var a in working) lb.Items.Add(new AlarmItem { A = a });
            lb.EndUpdate();
            guard = false;
            if (working.Count == 0) { LoadAlarm(null); return; }
            lb.SelectedIndex = -1;
            lb.SelectedIndex = Math.Max(0, Math.Min(select, working.Count - 1));
        }

        private void RefreshItem()
        {
            int i = lb.SelectedIndex;
            if (i < 0) return;
            guard = true;
            lb.Items[i] = lb.Items[i];
            guard = false;
        }

        private void Add(int kind)
        {
            Commit();
            var a = new AlarmDef
            {
                Kind = kind,
                Name = kind == AlarmDef.KindTimer ? "새 타이머" : "새 알람",
                Time = DateTime.Now.AddMinutes(5).ToString("HH:mm"),
                Date = Util.FormatDate(DateTime.Today),
                Sound = store.Cfg.LastAlarmSound,
                Volume = store.Cfg.LastAlarmVolume,
                PlayCount = store.Cfg.LastAlarmPlayCount,
            };
            working.Add(a);
            RefreshList(working.Count - 1);
            txtName.Focus(); txtName.SelectAll();
        }

        private void Duplicate()
        {
            if (current == null) return;
            Commit();
            var c = Util.Clone(current);
            c.Id = Util.NewId(); c.Name += " (복사)";
            working.Insert(lb.SelectedIndex + 1, c);
            RefreshList(lb.SelectedIndex + 1);
        }

        private void Delete()
        {
            int i = lb.SelectedIndex;
            if (i < 0) return;
            if (MessageBox.Show(this, "'" + working[i].Name + "' 을(를) 삭제할까요?\n(아래 [저장]을 눌러야 최종 반영됩니다)", "FF Todo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            current = null;
            working.RemoveAt(i);
            RefreshList(i);
        }

        private void MoveAlarm(int dir)
        {
            int i = lb.SelectedIndex, j = i + dir;
            if (i < 0 || j < 0 || j >= working.Count) return;
            Commit();
            var a = working[i]; working.RemoveAt(i); working.Insert(j, a);
            current = null;
            RefreshList(j);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { preview.Stop(); etClock.Stop(); etClock.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
