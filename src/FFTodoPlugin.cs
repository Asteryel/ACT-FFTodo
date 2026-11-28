using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Advanced_Combat_Tracker;

namespace FFTodo
{
    public class FFTodoPlugin : IActPluginV1, IPluginHost
    {
        private TabPage page;
        private Label status;
        private Store store;
        private FateWatcher fate;
        private AlertPlayer alert;
        private OverlayForm overlay;
        private SettingsControl settings;
        private Timer resetTimer;
        private Timer focusTimer;
        private Timer updateTimer;
        private Timer alarmTimer;
        private AlarmEngine alarms;
        private UpdateController updater;

        private string GetPluginPath()
        {
            try
            {
                var f = ActGlobals.oFormActMain.PluginGetSelfData(this)?.pluginFile;
                if (f != null) return f.FullName;
            }
            catch { }
            try { return typeof(FFTodoPlugin).Assembly.Location; } catch { return null; }
        }

        public void InitPlugin(TabPage pluginScreenSpace, Label pluginStatusText)
        {
            page = pluginScreenSpace;
            status = pluginStatusText;
            page.Text = "FF Todo";

            string dir = Path.Combine(ActGlobals.oFormActMain.AppDataFolder.FullName, "Config");
            store = new Store(Path.Combine(dir, "FFTodo.config.json"));
            store.Load();
            store.CheckResets();
            FateNames.Init(dir);

            fate = new FateWatcher();
            alert = new AlertPlayer();
            fate.FateAdded += OnFateAdded;
            fate.ForlornSpawned += OnForlorn;
            fate.ZoneChanged(ActGlobals.oFormActMain.CurrentZone);

            overlay = new OverlayForm(store, fate, OpenSettings);
            alarms = new AlarmEngine(store);
            overlay.Alarms = alarms;
            alarmTimer = new Timer { Interval = 250 };
            alarmTimer.Tick += (s, e) => { try { alarms.Tick(); } catch { } };
            alarmTimer.Start();
            settings = new SettingsControl(store, fate, this);
            settings.AttachAlarms(alarms);
            page.Controls.Add(settings);

            ApplyOverlay();

            resetTimer = new Timer { Interval = 30000 };
            resetTimer.Tick += (s, e) => store.CheckResets();
            resetTimer.Start();

            // 포그라운드 창이 바뀌는 즉시 반영 + 혹시 놓친 경우를 위한 보조 타이머
            GameFocus.StartHook(UpdateShown);
            focusTimer = new Timer { Interval = 300 };
            focusTimer.Tick += (s, e) => UpdateShown();
            focusTimer.Start();

            ActGlobals.oFormActMain.OnLogLineRead += OnLogLineRead;

            // 업데이트
            Updater.Cleanup(GetPluginPath());
            updater = new UpdateController(store, GetPluginPath, settings);
            settings.AttachUpdater(updater);
            if (store.Cfg.Update.AutoCheck)
            {
                updateTimer = new Timer { Interval = 8000 };
                updateTimer.Tick += (s, e) => { updateTimer.Stop(); updater.Check(false); };
                updateTimer.Start();
            }

            status.Text = "FF Todo v" + Updater.Current + " 시작됨";
        }

        public void DeInitPlugin()
        {
            try { ActGlobals.oFormActMain.OnLogLineRead -= OnLogLineRead; } catch { }
            resetTimer?.Stop(); resetTimer?.Dispose();
            focusTimer?.Stop(); focusTimer?.Dispose();
            updateTimer?.Stop(); updateTimer?.Dispose();
            alarmTimer?.Stop(); alarmTimer?.Dispose();
            GameFocus.StopHook();
            try { store?.Save(); } catch { }
            if (overlay != null && !overlay.IsDisposed) { overlay.Close(); overlay.Dispose(); }
            try { alert?.Dispose(); } catch { }
            if (status != null) status.Text = "FF Todo 종료됨";
        }

        // ---------------- 로그 ----------------
        private void OnLogLineRead(bool isImport, LogLineEventArgs e)
        {
            if (isImport) return;
            try
            {
                int type = e.detectedType;
                // 희망 잃은 소녀 (AddCombatant)
                string fl = FateWatcher.IsForlornCandidate(e.originalLogLine) ? e.originalLogLine
                          : FateWatcher.IsForlornCandidate(e.logLine) ? e.logLine : null;
                if (fl != null)
                {
                    ActGlobals.oFormActMain.BeginInvoke((Action)(() =>
                    {
                        try { fate.HandleCombatant(fl); }
                        catch (Exception ex) { fate.Log("처리 오류: " + ex.Message); }
                    }));
                    return;
                }

                string line = e.originalLogLine;
                if (string.IsNullOrEmpty(line) || !FateWatcher.IsRelevant(type, line)) line = e.logLine;
                if (!FateWatcher.IsRelevant(type, line)) return;

                var main = ActGlobals.oFormActMain;
                main.BeginInvoke((Action)(() =>
                {
                    try { fate.HandleLine(type, line, main.CurrentZone); }
                    catch (Exception ex) { fate.Log("처리 오류: " + ex.Message); }
                }));
            }
            catch { }
        }

        private void OnFateAdded(FateInfo f)
        {
            var s = store.Cfg.Fate;
            string what = f.Name + (f.Level > 0 ? " (Lv" + f.Level + ")" : "");
            if (!s.Enabled) { fate.Log("발생: " + what + "  → 알림 꺼짐"); return; }
            string result;
            try { result = alert.OnFate(s, f.Name, text => ActGlobals.oFormActMain.TTS(text)); }
            catch (Exception ex) { result = "오류: " + ex.Message; }
            fate.Log("발생: " + what + "  → " + result + (GameFocus.IsGameOrActForeground() ? "" : "  [게임 비활성 상태]"));
            overlay?.FlashIconNow();
        }

        private void OnForlorn(string name)
        {
            var s = store.Cfg.Fate;
            if (!s.ForlornEnabled) { fate.Log("★ 출현: " + name + "  → 알림 꺼짐"); return; }
            string result;
            try { result = alert.OnForlorn(s, name, text => ActGlobals.oFormActMain.TTS(text)); }
            catch (Exception ex) { result = "오류: " + ex.Message; }
            fate.Log("★ 출현: " + name + "  → " + result + (GameFocus.IsGameOrActForeground() ? "" : "  [게임 비활성 상태]"));
            overlay?.FlashIconNow();
        }

        public void TestForlornAlert()
        {
            var r = alert.OnForlorn(store.Cfg.Fate, "희망 잃은 소녀", text => ActGlobals.oFormActMain.TTS(text));
            fate.Log("★ 테스트 → " + r);
        }

        // ---------------- 표시 제어 ----------------
        private bool lastFocusShow = true;

        private void UpdateShown()
        {
            if (overlay == null || overlay.IsDisposed) return;
            var o = store.Cfg.Overlay;
            bool show = o.Visible;
            if (show && o.HideWhenGameInactive)
            {
                // 창 전환 도중 '포그라운드 창 없음' 순간은 이전 상태 유지 (깜빡임 방지)
                var st = GameFocus.Check();
                if (st != FocusState.Unknown) lastFocusShow = st == FocusState.Active;
                show = lastFocusShow;
            }
            overlay.SetShown(show);
        }

        // ---------------- IPluginHost ----------------
        public void ApplyOverlay()
        {
            if (overlay == null || overlay.IsDisposed) return;
            overlay.ApplySettings();
            UpdateShown();
        }

        public void ResetOverlayPosition()
        {
            overlay.SetFolded(false);
            overlay.ResetPosition();
        }

        public void TestFateAlert()
        {
            var r = alert.OnFate(store.Cfg.Fate, "흩어진 기억", text => ActGlobals.oFormActMain.TTS(text), ignoreCooldown: true);
            fate.Log("테스트 → " + r);
        }

        private void OpenSettings()
        {
            Control c = page;
            while (c != null)
            {
                if (c is TabPage tp && tp.Parent is TabControl tc) tc.SelectedTab = tp;
                c = c.Parent;
            }
            var main = ActGlobals.oFormActMain;
            if (main.WindowState == FormWindowState.Minimized) main.WindowState = FormWindowState.Normal;
            main.Show();
            main.Activate();
            main.BringToFront();
        }
    }

    public enum FocusState { Active, Inactive, Unknown }

    /// <summary>현재 포그라운드 창이 FF14 또는 ACT(이 프로세스)인지 확인</summary>
    public static class GameFocus
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        private delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventDelegate proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

        private static uint cachedPid;
        private static bool cachedIsGame;
        private static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        private static IntPtr hook = IntPtr.Zero;
        private static WinEventDelegate hookProc; // GC 방지

        public static FocusState Check()
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return FocusState.Unknown;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0) return FocusState.Unknown;
            if (pid == selfPid) return FocusState.Active;
            if (pid != cachedPid)
            {
                cachedPid = pid;
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                        cachedIsGame = p.ProcessName.StartsWith("ffxiv", StringComparison.OrdinalIgnoreCase);
                }
                catch { cachedIsGame = false; }
            }
            return cachedIsGame ? FocusState.Active : FocusState.Inactive;
        }

        public static bool IsGameOrActForeground() => Check() != FocusState.Inactive;

        /// <summary>EVENT_SYSTEM_FOREGROUND 훅 (UI 스레드에서 호출해야 함)</summary>
        public static void StartHook(Action onChange)
        {
            StopHook();
            hookProc = (h, ev, hwnd, o, c, t, tm) => { try { onChange(); } catch { } };
            hook = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, hookProc, 0, 0, 0x0000 /*OUTOFCONTEXT*/);
        }

        public static void StopHook()
        {
            if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
            hookProc = null;
        }
    }
}
