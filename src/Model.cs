using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace FFTodo
{
    // ======================= 데이터 모델 =======================

    public class TaskItem
    {
        public string Text { get; set; } = "";
        /// <summary>false 이면 체크박스 없이 텍스트만 표시 (메모용)</summary>
        public bool Checkable { get; set; } = true;

        public TaskItem() { }
        public TaskItem(string text, bool checkable = true) { Text = text; Checkable = checkable; }

        /// <summary>HTML 오버레이 시절 형식("[*] " 접두어 = 체크 없음)을 변환</summary>
        public static TaskItem FromLegacy(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (s.StartsWith("[*] ")) return new TaskItem(s.Substring(4).Trim(), false);
            return new TaskItem(s.Trim(), true);
        }
    }

    public class CounterDef
    {
        public string Id { get; set; } = Util.NewId();
        public string Label { get; set; } = "";
        public int Target { get; set; } = 100;
        /// <summary>버튼 증감값, 쉼표 구분 (예: "10, 100, -10")</summary>
        public string Steps { get; set; } = "1";

        public IEnumerable<int> ParseSteps()
        {
            foreach (var s in (Steps ?? "").Split(','))
                if (int.TryParse(s.Trim(), out int v) && v != 0) yield return v;
        }
    }

    public class TodoGroup
    {
        public string Id { get; set; } = Util.NewId();
        public string Title { get; set; } = "";
        public bool NoDate { get; set; }
        public string Start { get; set; } = "";
        public string End { get; set; } = "";
        public string Url { get; set; } = "";
        public List<TaskItem> Daily { get; set; } = new List<TaskItem>();
        public List<TaskItem> Weekly { get; set; } = new List<TaskItem>();
        public List<TaskItem> Once { get; set; } = new List<TaskItem>();
        public List<CounterDef> Counters { get; set; } = new List<CounterDef>();
    }

    public class OverlaySettings
    {
        public bool Visible { get; set; } = true;
        public bool Locked { get; set; } = false;
        public int X { get; set; } = 80;
        public int Y { get; set; } = 120;
        public int W { get; set; } = 300;
        public int H { get; set; } = 460;
        public double Opacity { get; set; } = 0.85;
        public bool Folded { get; set; } = false;
        public bool AutoFold { get; set; } = false;
        public int AutoFoldSec { get; set; } = 10;
        public bool Animation { get; set; } = true;
        public bool ShowProgress { get; set; } = true;
        /// <summary>오버레이 상단에 에오르제아 시간 표시</summary>
        public bool ShowEt { get; set; } = true;
        public float FontSize { get; set; } = 9.5f;
        /// <summary>파일 경로 또는 data:image/...;base64,... 문자열</summary>
        public string IconPath { get; set; } = "";
        public int IconSize { get; set; } = 40;
        /// <summary>게임(또는 ACT) 창이 활성화되어 있을 때만 오버레이 표시</summary>
        public bool HideWhenGameInactive { get; set; } = true;
        /// <summary>전역 단축키 (System.Windows.Forms.Keys 값, 0 = 없음)</summary>
        public int HotkeyToggle { get; set; } = 0;
        public int HotkeyFold { get; set; } = 0;
        /// <summary>컷신 중 숨기기 (OverlayPlugin 필요)</summary>
        public bool HideInCutscene { get; set; } = true;
    }

    public class FateSettings
    {
        public bool Enabled { get; set; } = true;
        public bool Chime { get; set; } = true;
        public int Volume { get; set; } = 60;
        public string WavPath { get; set; } = "";
        public bool UseTts { get; set; } = false;
        public string TtsText { get; set; } = "돌발임무";
        public int TtsVolume { get; set; } = 80;
        /// <summary>TTS 로 돌발 이름까지 읽기</summary>
        public bool TtsReadName { get; set; } = false;
        /// <summary>'희망 잃은 소녀' 출현 알림</summary>
        public bool ForlornEnabled { get; set; } = true;
        /// <summary>비워두면 기본 알림음을 두 번 울림</summary>
        public string ForlornWavPath { get; set; } = "";
        public string ForlornTtsText { get; set; } = "희망 잃은 소녀";
        public int ForlornVolume { get; set; } = 70;
        public int CooldownSec { get; set; } = 5;
        public bool ShowInOverlay { get; set; } = true;
    }

    /// <summary>알람 / 타이머 정의 (편집기에서 바뀌는 값)</summary>
    public class AlarmDef
    {
        public const int KindClock = 0, KindTimer = 1;

        public string Id { get; set; } = Util.NewId();
        public string Name { get; set; } = "새 알람";
        public bool Enabled { get; set; } = true;
        public int Kind { get; set; } = KindClock;
        /// <summary>true = 에오르제아 시간(ET) 기준 (시각 알람: ET 시각, 타이머: ET 시간 길이)</summary>
        public bool UseEt { get; set; } = false;

        // ---- 시각 알람 ----
        /// <summary>"HH:mm"</summary>
        public string Time { get; set; } = "09:00";
        /// <summary>true = 특정 날짜 한 번, false = 요일 반복</summary>
        public bool OnceDate { get; set; } = false;
        public string Date { get; set; } = "";
        /// <summary>울릴 요일 (DayOfWeek 값 0=일 ~ 6=토)</summary>
        public List<int> Days { get; set; } = new List<int> { 0, 1, 2, 3, 4, 5, 6 };
        /// <summary>첫 알람 뒤 N분마다 다시 울림 (0 = 반복 없음)</summary>
        public int RepeatEveryMin { get; set; } = 0;
        /// <summary>추가로 울릴 횟수 (0 = 그날 끝까지)</summary>
        public int RepeatTimes { get; set; } = 0;

        // ---- 타이머 ----
        public int DurationSec { get; set; } = 600;
        /// <summary>끝나면 자동으로 다시 시작</summary>
        public bool TimerRepeat { get; set; } = false;
        /// <summary>자동 반복 횟수 (0 = 멈출 때까지 무한)</summary>
        public int TimerRepeatTimes { get; set; } = 0;

        // ---- 소리 ----
        /// <summary>Windows\Media 의 파일 이름 또는 전체 경로</summary>
        public string Sound { get; set; } = "Alarm01.wav";
        public int Volume { get; set; } = 70;
        /// <summary>소리 반복 재생 횟수</summary>
        public int PlayCount { get; set; } = 3;
    }

    /// <summary>타이머 실행 상태 (편집기와 별도로 보관)</summary>
    public class AlarmRuntime
    {
        public bool Running { get; set; }
        /// <summary>실행 중일 때 끝나는 시각 (UTC ticks)</summary>
        public long EndsAtUtc { get; set; }
        /// <summary>일시정지 상태의 남은 시간 (ms, 0 = 처음부터)</summary>
        public long PausedRemainingMs { get; set; }
        /// <summary>이번 실행에서 자동 반복한 횟수</summary>
        public int Cycles { get; set; }
    }

    public class UpdateSettings
    {
        public bool AutoCheck { get; set; } = true;
        public string SkippedVersion { get; set; } = "";
        public long LastCheckUtc { get; set; }
    }

    public class TodoState
    {
        public Dictionary<string, bool> Checks { get; set; } = new Dictionary<string, bool>();
        public Dictionary<string, int> Counts { get; set; } = new Dictionary<string, int>();
        public Dictionary<string, bool> Folds { get; set; } = new Dictionary<string, bool>();
        /// <summary>마지막 리셋 시각 (UTC ticks)</summary>
        public long LastDailyReset { get; set; }
        public long LastWeeklyReset { get; set; }
    }

    public class TodoLists
    {
        public List<TaskItem> Daily { get; set; } = new List<TaskItem>();
        public List<TaskItem> Weekly { get; set; } = new List<TaskItem>();
        public List<TodoGroup> Groups { get; set; } = new List<TodoGroup>();
    }

    public class Config
    {
        public int Version { get; set; } = 2;
        public TodoLists Todo { get; set; } = new TodoLists();
        public TodoState State { get; set; } = new TodoState();
        public OverlaySettings Overlay { get; set; } = new OverlaySettings();
        public FateSettings Fate { get; set; } = new FateSettings();
        public UpdateSettings Update { get; set; } = new UpdateSettings();
        public List<AlarmDef> Alarms { get; set; } = new List<AlarmDef>();
        public Dictionary<string, AlarmRuntime> AlarmRt { get; set; } = new Dictionary<string, AlarmRuntime>();
        /// <summary>오버레이 알람 칸 펼침 여부 / 접혔을 때 표시 개수</summary>
        public bool AlarmPanelExpanded { get; set; } = false;
        public int AlarmPanelCount { get; set; } = 3;
        /// <summary>새 알람의 기본 소리 (최근에 고른 값)</summary>
        public string LastAlarmSound { get; set; } = "Alarm01.wav";
        public int LastAlarmVolume { get; set; } = 70;
        public int LastAlarmPlayCount { get; set; } = 3;

        public static Config CreateDefault()
        {
            var c = new Config();
            c.Todo.Daily.Add(new TaskItem("무작위: 레벨링"));
            c.Todo.Daily.Add(new TaskItem("무작위: 토벌전"));
            c.Todo.Weekly.Add(new TaskItem("쿠로의 공상 수첩"));
            return c;
        }

        public void Normalize()
        {
            if (Todo == null) Todo = new TodoLists();
            if (Todo.Daily == null) Todo.Daily = new List<TaskItem>();
            if (Todo.Weekly == null) Todo.Weekly = new List<TaskItem>();
            if (Todo.Groups == null) Todo.Groups = new List<TodoGroup>();
            foreach (var g in Todo.Groups)
            {
                if (string.IsNullOrEmpty(g.Id)) g.Id = Util.NewId();
                if (g.Daily == null) g.Daily = new List<TaskItem>();
                if (g.Weekly == null) g.Weekly = new List<TaskItem>();
                if (g.Once == null) g.Once = new List<TaskItem>();
                if (g.Counters == null) g.Counters = new List<CounterDef>();
                foreach (var c in g.Counters) if (string.IsNullOrEmpty(c.Id)) c.Id = Util.NewId();
            }
            if (State == null) State = new TodoState();
            if (State.Checks == null) State.Checks = new Dictionary<string, bool>();
            if (State.Counts == null) State.Counts = new Dictionary<string, int>();
            if (State.Folds == null) State.Folds = new Dictionary<string, bool>();
            if (Overlay == null) Overlay = new OverlaySettings();
            if (Fate == null) Fate = new FateSettings();
            if (Update == null) Update = new UpdateSettings();
            if (Alarms == null) Alarms = new List<AlarmDef>();
            if (AlarmRt == null) AlarmRt = new Dictionary<string, AlarmRuntime>();
            foreach (var a in Alarms)
            {
                if (string.IsNullOrEmpty(a.Id)) a.Id = Util.NewId();
                if (a.Days == null) a.Days = new List<int>();
                if (a.DurationSec < 1) a.DurationSec = 60;
                if (a.PlayCount < 1) a.PlayCount = 1;
            }
            if (AlarmPanelCount < 1) AlarmPanelCount = 3;
            if (Overlay.W < 160) Overlay.W = 160;
            if (Overlay.H < 120) Overlay.H = 120;
            if (Overlay.Opacity < 0.1 || Overlay.Opacity > 1) Overlay.Opacity = 0.85;
            if (Overlay.FontSize < 7 || Overlay.FontSize > 24) Overlay.FontSize = 9.5f;
            if (Overlay.AutoFoldSec < 1) Overlay.AutoFoldSec = 10;
            if (Overlay.IconSize < 20 || Overlay.IconSize > 128) Overlay.IconSize = 40;
        }
    }

    // ======================= 상태 키 =======================

    public static class Keys
    {
        public static string Daily(string text) => "d|" + text;
        public static string Weekly(string text) => "w|" + text;
        public static string GroupDaily(string gid, string text) => "gd|" + gid + "|" + text;
        public static string GroupWeekly(string gid, string text) => "gw|" + gid + "|" + text;
        public static string GroupOnce(string gid, string text) => "go|" + gid + "|" + text;
        public static string Counter(string gid, string cid) => "c|" + gid + "|" + cid;
        public const string FoldDaily = "fold|daily";
        public const string FoldWeekly = "fold|weekly";
        public const string FoldFate = "fold|fate";
        public static string FoldGroup(string gid) => "fold|" + gid;
    }

    public enum GroupPhase { Hidden, Active, Permanent, Expired }

    public static class Util
    {
        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 10);

        public static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };

        public static T Clone<T>(T obj)
        {
            var js = Json();
            return js.Deserialize<T>(js.Serialize(obj));
        }

        /// <summary>"2023-1-9", "2023.01.09", "2023/1/9" 모두 허용</summary>
        public static bool TryParseDate(string s, out DateTime d)
        {
            d = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var parts = s.Trim().Split(new[] { '-', '.', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) return false;
            if (!int.TryParse(parts[0], out int y) || !int.TryParse(parts[1], out int m) || !int.TryParse(parts[2], out int day)) return false;
            try { d = new DateTime(y, m, day); return true; } catch { return false; }
        }

        public static string FormatDate(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static GroupPhase GetPhase(TodoGroup g, DateTime todayLocal)
        {
            if (g.NoDate) return GroupPhase.Permanent;
            if (!TryParseDate(g.Start, out var s) || !TryParseDate(g.End, out var e)) return GroupPhase.Hidden;
            var t = todayLocal.Date;
            if (t < s.Date) return GroupPhase.Hidden;
            if (t <= e.Date) return GroupPhase.Active;
            return GroupPhase.Expired;
        }

        public static string DdayString(TodoGroup g, DateTime todayLocal)
        {
            if (!TryParseDate(g.End, out var e)) return "ERR";
            int diff = (int)(e.Date - todayLocal.Date).TotalDays;
            return diff == 0 ? "D-Day" : (diff > 0 ? "D-" + diff : "END");
        }

        // ---- 리셋 기준 시각 (게임 서버 기준: 일일 15:00 UTC = 한국 00:00, 주간 화 08:00 UTC = 한국 화 17:00) ----
        public static DateTime LastDailyBoundaryUtc(DateTime utcNow)
        {
            var b = utcNow.Date.AddHours(15);
            if (utcNow < b) b = b.AddDays(-1);
            return b;
        }

        public static DateTime LastWeeklyBoundaryUtc(DateTime utcNow)
        {
            var b = utcNow.Date.AddHours(8);
            int diff = ((int)b.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7;
            b = b.AddDays(-diff);
            if (b > utcNow) b = b.AddDays(-7);
            return b;
        }
    }

    // ======================= 저장소 =======================

    public class Store
    {
        public Config Cfg { get; private set; }
        public string FilePath { get; }
        public event Action Changed;
        /// <summary>할일 구조(그룹 삭제/가져오기 등)가 편집기 밖에서 바뀌었을 때</summary>
        public event Action StructureChanged;

        public Store(string filePath) { FilePath = filePath; }

        public void Load()
        {
            Config c = null;
            try
            {
                if (File.Exists(FilePath))
                    c = Util.Json().Deserialize<Config>(File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch
            {
                try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            }
            Cfg = c ?? Config.CreateDefault();
            Cfg.Normalize();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Util.Json().Serialize(Cfg), Encoding.UTF8);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch { /* 저장 실패는 다음 저장 시 재시도 */ }
        }

        public void Replace(Config c)
        {
            c.Normalize();
            Cfg = c;
            Save();
            RaiseChanged();
        }

        public void RaiseChanged() => Changed?.Invoke();

        // ---- 체크 / 카운터 / 접기 ----
        public bool IsChecked(string key) => Cfg.State.Checks.TryGetValue(key, out bool v) && v;

        public void ToggleCheck(string key)
        {
            Cfg.State.Checks[key] = !IsChecked(key);
            Save(); RaiseChanged();
        }

        public int GetCount(string key) => Cfg.State.Counts.TryGetValue(key, out int v) ? v : 0;

        public void AddCount(string key, int delta)
        {
            Cfg.State.Counts[key] = GetCount(key) + delta;
            Save(); RaiseChanged();
        }

        public bool IsFolded(string key) => Cfg.State.Folds.TryGetValue(key, out bool v) && v;

        public void ToggleFold(string key)
        {
            Cfg.State.Folds[key] = !IsFolded(key);
            Save(); RaiseChanged();
        }

        public void DeleteGroup(string gid)
        {
            Cfg.Todo.Groups.RemoveAll(g => g.Id == gid);
            PruneState();
            Save(); RaiseChanged();
            StructureChanged?.Invoke();
        }

        /// <summary>일일/주간 자동 리셋. 리셋이 일어났으면 true</summary>
        public bool CheckResets()
        {
            var now = DateTime.UtcNow;
            bool changed = false;
            var st = Cfg.State;

            var db = Util.LastDailyBoundaryUtc(now);
            if (st.LastDailyReset == 0) { st.LastDailyReset = now.Ticks; changed = true; }
            else if (new DateTime(st.LastDailyReset, DateTimeKind.Utc) < db)
            {
                ClearChecks("d|", "gd|");
                st.LastDailyReset = now.Ticks; changed = true;
            }

            var wb = Util.LastWeeklyBoundaryUtc(now);
            if (st.LastWeeklyReset == 0) { st.LastWeeklyReset = now.Ticks; changed = true; }
            else if (new DateTime(st.LastWeeklyReset, DateTimeKind.Utc) < wb)
            {
                ClearChecks("w|", "gw|");
                st.LastWeeklyReset = now.Ticks; changed = true;
            }

            if (changed) { Save(); RaiseChanged(); }
            return changed;
        }

        private void ClearChecks(params string[] prefixes)
        {
            foreach (var k in Cfg.State.Checks.Keys.ToList())
                if (prefixes.Any(p => k.StartsWith(p))) Cfg.State.Checks.Remove(k);
        }

        /// <summary>삭제된 항목/그룹의 상태값 정리</summary>
        public void PruneState()
        {
            var t = Cfg.Todo;
            var valid = new HashSet<string>();
            foreach (var i in t.Daily) valid.Add(Keys.Daily(i.Text));
            foreach (var i in t.Weekly) valid.Add(Keys.Weekly(i.Text));
            var folds = new HashSet<string> { Keys.FoldDaily, Keys.FoldWeekly, Keys.FoldFate };
            foreach (var g in t.Groups)
            {
                foreach (var i in g.Daily) valid.Add(Keys.GroupDaily(g.Id, i.Text));
                foreach (var i in g.Weekly) valid.Add(Keys.GroupWeekly(g.Id, i.Text));
                foreach (var i in g.Once) valid.Add(Keys.GroupOnce(g.Id, i.Text));
                foreach (var c in g.Counters) valid.Add(Keys.Counter(g.Id, c.Id));
                folds.Add(Keys.FoldGroup(g.Id));
            }
            foreach (var k in Cfg.State.Checks.Keys.ToList()) if (!valid.Contains(k)) Cfg.State.Checks.Remove(k);
            foreach (var k in Cfg.State.Counts.Keys.ToList()) if (!valid.Contains(k)) Cfg.State.Counts.Remove(k);
            foreach (var k in Cfg.State.Folds.Keys.ToList()) if (!folds.Contains(k)) Cfg.State.Folds.Remove(k);
        }
    }
}
