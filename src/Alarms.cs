using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FFTodo
{
    /// <summary>Windows 기본 소리 목록과 경로 처리</summary>
    public static class WinSounds
    {
        public static string MediaDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");

        /// <summary>(파일 이름, 표시 이름) — 알람/벨소리를 앞쪽에</summary>
        public static List<(string file, string label)> List()
        {
            var result = new List<(string, string)>();
            try
            {
                var files = Directory.GetFiles(MediaDir, "*.wav").Select(Path.GetFileName).ToList();
                int Rank(string f) => f.StartsWith("Alarm", StringComparison.OrdinalIgnoreCase) ? 0 : f.StartsWith("Ring", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                foreach (var f in files.OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                    result.Add((f, Label(f)));
            }
            catch { }
            return result;
        }

        public static string Label(string file)
        {
            if (string.IsNullOrEmpty(file)) return "(없음)";
            if (Path.IsPathRooted(file)) return "사용자 파일: " + Path.GetFileName(file);
            var n = Path.GetFileNameWithoutExtension(file);
            if (n.StartsWith("Alarm", StringComparison.OrdinalIgnoreCase) && n.Length > 5) return "알람 " + n.Substring(5);
            if (n.StartsWith("Ring", StringComparison.OrdinalIgnoreCase) && n.Length > 4 && char.IsDigit(n[4])) return "벨소리 " + n.Substring(4);
            return n;
        }

        public static string Resolve(string sound)
        {
            if (string.IsNullOrWhiteSpace(sound)) return null;
            var p = Path.IsPathRooted(sound) ? sound : Path.Combine(MediaDir, sound);
            return File.Exists(p) ? p : null;
        }
    }

    /// <summary>소리 파일을 지정 볼륨으로 N 번 반복 재생</summary>
    public class SoundLoop
    {
        private System.Windows.Media.MediaPlayer mp;
        private readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 100 };
        private int remaining;
        private DateTime gapUntil = DateTime.MinValue;
        private DateTime startedAt;
        public bool Playing { get; private set; }
        public event Action Finished;

        public SoundLoop()
        {
            poll.Tick += (s, e) => Poll();
        }

        public void Start(string path, int volume, int count)
        {
            Stop();
            if (path == null) { Finished?.Invoke(); return; }
            mp = new System.Windows.Media.MediaPlayer { Volume = Math.Max(0, Math.Min(100, volume)) / 100.0 };
            mp.Open(new Uri(Path.GetFullPath(path)));
            remaining = Math.Max(1, count);
            Playing = true;
            PlayOnce();
            poll.Start();
        }

        private void PlayOnce()
        {
            remaining--;
            startedAt = DateTime.Now;
            mp.Position = TimeSpan.Zero;
            mp.Play();
        }

        private void Poll()
        {
            if (mp == null) return;
            if (gapUntil != DateTime.MinValue)
            {
                if (DateTime.Now < gapUntil) return;
                gapUntil = DateTime.MinValue;
                PlayOnce();
                return;
            }
            bool ended = mp.NaturalDuration.HasTimeSpan
                ? mp.Position >= mp.NaturalDuration.TimeSpan - TimeSpan.FromMilliseconds(30)
                : (DateTime.Now - startedAt).TotalSeconds > 30; // 길이를 못 읽으면 30초 후 종료로 간주
            if (!ended) return;
            if (remaining > 0) { mp.Stop(); gapUntil = DateTime.Now.AddMilliseconds(350); return; }
            Stop();
            Finished?.Invoke();
        }

        public void Stop()
        {
            poll.Stop();
            gapUntil = DateTime.MinValue;
            if (mp != null) { try { mp.Stop(); mp.Close(); } catch { } mp = null; }
            Playing = false;
        }
    }

    /// <summary>오버레이에 표시할 알람 한 줄</summary>
    public class AlarmView
    {
        public AlarmDef Def;
        public bool Ringing;
        /// <summary>정렬 기준 시각 (다음 울림 / 타이머 종료). 없으면 MaxValue</summary>
        public DateTime When;
        public bool TimerRunning;
        public TimeSpan TimerRemaining;
    }

    /// <summary>알람 / 타이머 동작</summary>
    public class AlarmEngine
    {
        private readonly Store store;
        private DateTime lastCheck = DateTime.Now;

        private class Ring { public string Id; public SoundLoop Loop; public DateTime Since; }
        private readonly Dictionary<string, Ring> ringing = new Dictionary<string, Ring>();

        public event Action Changed;
        /// <summary>알람이 울리기 시작함 (이름)</summary>
        public event Action<AlarmDef> Fired;

        public AlarmEngine(Store store)
        {
            this.store = store;
            NormalizeTimers();
        }

        private List<AlarmDef> Defs => store.Cfg.Alarms;

        public AlarmRuntime Rt(string id)
        {
            if (!store.Cfg.AlarmRt.TryGetValue(id, out var r)) { r = new AlarmRuntime(); store.Cfg.AlarmRt[id] = r; }
            return r;
        }

        /// <summary>ACT 를 꺼 둔 사이 끝난 타이머 정리 (반복 타이머는 다음 주기로 맞춤)</summary>
        private void NormalizeTimers()
        {
            var now = DateTime.UtcNow;
            foreach (var a in Defs.Where(x => x.Kind == AlarmDef.KindTimer))
            {
                var r = Rt(a.Id);
                if (!r.Running) continue;
                var end = new DateTime(r.EndsAtUtc, DateTimeKind.Utc);
                if (end > now) continue;
                if (a.TimerRepeat)
                {
                    long dur = RealDurationTicks(a);
                    long behind = now.Ticks - end.Ticks;
                    long cycles = behind / dur + 1;
                    r.EndsAtUtc = end.Ticks + cycles * dur;
                    r.Cycles += (int)Math.Min(int.MaxValue, cycles);
                    if (a.TimerRepeatTimes > 0 && r.Cycles > a.TimerRepeatTimes) { r.Running = false; r.PausedRemainingMs = 0; r.Cycles = 0; }
                }
                else { r.Running = false; r.PausedRemainingMs = 0; r.Cycles = 0; }
            }
        }

        /// <summary>편집기에서 저장한 뒤 호출: 지워진 알람 정리</summary>
        public void OnDefsChanged()
        {
            var ids = new HashSet<string>(Defs.Select(a => a.Id));
            foreach (var k in store.Cfg.AlarmRt.Keys.ToList()) if (!ids.Contains(k)) store.Cfg.AlarmRt.Remove(k);
            foreach (var k in ringing.Keys.ToList()) if (!ids.Contains(k)) StopRinging(k);
            foreach (var a in Defs) if (a.Kind != AlarmDef.KindTimer && store.Cfg.AlarmRt.ContainsKey(a.Id)) store.Cfg.AlarmRt.Remove(a.Id);
            store.Save();
            Changed?.Invoke();
        }

        /// <summary>타이머 한 주기의 현실 길이 (ET 타이머면 변환)</summary>
        public static long RealDurationTicks(AlarmDef a)
        {
            long t = Math.Max(1, a.DurationSec) * TimeSpan.TicksPerSecond;
            // ET 1초 = 현실 175/3600 초 (정수 계산으로 오차 없이)
            return a.UseEt ? Math.Max(TimeSpan.TicksPerMillisecond * 100, t / 3600 * 175) : t;
        }

        // ================= 시각 계산 =================
        public static bool TryParseTime(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var p = s.Trim().Split(':');
            if (p.Length < 2 || !int.TryParse(p[0], out int h) || !int.TryParse(p[1], out int m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            t = new TimeSpan(h, m, 0);
            return true;
        }

        /// <summary>해당 날짜에 시작하는 울림 시각들</summary>
        private static IEnumerable<DateTime> OccurrencesOn(AlarmDef a, DateTime day)
        {
            if (!TryParseTime(a.Time, out var t)) yield break;
            if (a.OnceDate)
            {
                if (!Util.TryParseDate(a.Date, out var d) || d.Date != day.Date) yield break;
            }
            else if (a.Days == null || !a.Days.Contains((int)day.DayOfWeek)) yield break;

            var first = day.Date + t;
            yield return first;
            if (a.RepeatEveryMin <= 0) yield break;
            var step = TimeSpan.FromMinutes(a.RepeatEveryMin);
            if (a.RepeatTimes > 0)
                for (int k = 1; k <= a.RepeatTimes; k++) yield return first + TimeSpan.FromTicks(step.Ticks * k);
            else
                for (var x = first + step; x < day.Date.AddDays(1); x += step) yield return x;
        }

        /// <summary>after 보다 뒤의 가장 가까운 울림 시각 (없으면 null)</summary>
        public static DateTime? NextOccurrence(AlarmDef a, DateTime after)
        {
            if (a.UseEt) return NextEtOccurrence(a, after);
            DateTime? best = null;
            for (int d = -2; d <= 8; d++)
            {
                var day = after.Date.AddDays(d);
                foreach (var o in OccurrencesOn(a, day))
                    if (o > after && (best == null || o < best)) best = o;
                if (best != null && day > best.Value.Date) break;
            }
            return best;
        }

        /// <summary>ET 시각 알람: 매 ET 하루(현실 70분)마다 같은 ET 시각에 울림 (+ ET 분 단위 반복)</summary>
        private static DateTime? NextEtOccurrence(AlarmDef a, DateTime after)
        {
            if (!TryParseTime(a.Time, out var t)) return null;
            long etNow = EorzeaTime.ToEtMs(after);
            long day = EorzeaTime.DayMs;
            long dayStart = (long)Math.Floor(etNow / (double)day) * day;
            long offset = (long)t.TotalMilliseconds;
            long? best = null;
            for (int d = -1; d <= 1; d++)
            {
                long first = dayStart + d * day + offset;
                var list = new List<long> { first };
                if (a.RepeatEveryMin > 0)
                {
                    long step = a.RepeatEveryMin * 60000L;
                    if (a.RepeatTimes > 0) for (int k = 1; k <= a.RepeatTimes; k++) list.Add(first + step * k);
                    else for (long x = first + step; x < dayStart + (d + 1) * day; x += step) list.Add(x);
                }
                foreach (var o in list)
                    if (o > etNow && (best == null || o < best)) best = o;
            }
            if (best == null) return null;
            var real = EorzeaTime.FromEtMs(best.Value);
            return real > after ? real : after.AddMilliseconds(1);
        }

        // ================= 매 틱 =================
        /// <summary>UI 스레드에서 약 0.25초마다 호출</summary>
        public void Tick()
        {
            var now = DateTime.Now;
            if (now < lastCheck.AddMinutes(-5) || now > lastCheck.AddHours(1)) lastCheck = now; // 시계 변경/절전 복귀: 밀린 알람 몰아서 울리지 않음
            bool changed = false;

            foreach (var a in Defs.ToList())
            {
                if (!a.Enabled) continue;
                if (a.Kind == AlarmDef.KindClock)
                {
                    var next = NextOccurrence(a, lastCheck);
                    if (next != null && next.Value <= now) { Fire(a); changed = true; }
                }
                else
                {
                    var r = Rt(a.Id);
                    if (!r.Running) continue;
                    var end = new DateTime(r.EndsAtUtc, DateTimeKind.Utc).ToLocalTime();
                    if (end > now) continue;
                    Fire(a);
                    changed = true;
                    if (a.TimerRepeat && (a.TimerRepeatTimes == 0 || r.Cycles < a.TimerRepeatTimes))
                    {
                        r.Cycles++;
                        // 이전 종료 시각에서 이어서 계산 (반복할수록 늦어지지 않게)
                        long dur = RealDurationTicks(a);
                        r.EndsAtUtc += dur;
                        if (r.EndsAtUtc <= DateTime.UtcNow.Ticks) r.EndsAtUtc = DateTime.UtcNow.Ticks + dur;
                    }
                    else { r.Running = false; r.PausedRemainingMs = 0; r.Cycles = 0; }
                    store.Save();
                }
            }
            lastCheck = now;

            // 소리가 끝나고 1분 지난 울림 표시는 자동으로 정리
            foreach (var k in ringing.Keys.ToList())
            {
                var rg = ringing[k];
                if (!rg.Loop.Playing && (now - rg.Since).TotalSeconds > 60) { ringing.Remove(k); changed = true; }
            }
            if (changed) Changed?.Invoke();
        }

        private void Fire(AlarmDef a)
        {
            StopRinging(a.Id);
            var loop = new SoundLoop();
            var rg = new Ring { Id = a.Id, Loop = loop, Since = DateTime.Now };
            ringing[a.Id] = rg;
            loop.Finished += () => { rg.Since = DateTime.Now; Changed?.Invoke(); };
            try { loop.Start(WinSounds.Resolve(a.Sound), a.Volume, a.PlayCount); } catch { }
            Fired?.Invoke(a);
        }

        public bool IsRinging(string id) => ringing.ContainsKey(id);
        public bool AnyRinging => ringing.Count > 0;

        public void StopRinging(string id)
        {
            if (ringing.TryGetValue(id, out var rg)) { rg.Loop.Stop(); ringing.Remove(id); Changed?.Invoke(); }
        }

        // ================= 타이머 조작 =================
        public void TimerStart(string id)
        {
            var a = Defs.FirstOrDefault(x => x.Id == id); if (a == null) return;
            var r = Rt(id);
            if (r.Running) return;
            long ms = r.PausedRemainingMs > 0 ? r.PausedRemainingMs : RealDurationTicks(a) / TimeSpan.TicksPerMillisecond;
            r.EndsAtUtc = DateTime.UtcNow.Ticks + ms * TimeSpan.TicksPerMillisecond;
            r.Running = true;
            r.PausedRemainingMs = 0;
            StopRinging(id);
            store.Save(); Changed?.Invoke();
        }

        public void TimerPause(string id)
        {
            var r = Rt(id);
            if (!r.Running) return;
            r.PausedRemainingMs = Math.Max(1, (r.EndsAtUtc - DateTime.UtcNow.Ticks) / TimeSpan.TicksPerMillisecond);
            r.Running = false;
            store.Save(); Changed?.Invoke();
        }

        public void TimerReset(string id)
        {
            var r = Rt(id);
            r.Running = false; r.PausedRemainingMs = 0; r.Cycles = 0;
            StopRinging(id);
            store.Save(); Changed?.Invoke();
        }

        public TimeSpan TimerRemaining(AlarmDef a)
        {
            var r = Rt(a.Id);
            if (r.Running) return TimeSpan.FromTicks(Math.Max(0, r.EndsAtUtc - DateTime.UtcNow.Ticks));
            if (r.PausedRemainingMs > 0) return TimeSpan.FromMilliseconds(r.PausedRemainingMs);
            return TimeSpan.FromTicks(RealDurationTicks(a));
        }

        // ================= 표시 목록 =================
        /// <summary>울리는 중 → 가까운 시각 순 → 멈춘 타이머 순</summary>
        public List<AlarmView> Views()
        {
            var now = DateTime.Now;
            var list = new List<AlarmView>();
            foreach (var a in Defs)
            {
                bool ring = ringing.ContainsKey(a.Id);
                if (!a.Enabled && !ring) continue;
                var v = new AlarmView { Def = a, Ringing = ring, When = DateTime.MaxValue };
                if (a.Kind == AlarmDef.KindClock)
                {
                    var n = NextOccurrence(a, now);
                    if (n == null && !ring) continue; // 지난 1회성 알람
                    if (n != null) v.When = n.Value;
                }
                else
                {
                    var r = Rt(a.Id);
                    v.TimerRunning = r.Running;
                    v.TimerRemaining = TimerRemaining(a);
                    if (r.Running) v.When = now + v.TimerRemaining;
                }
                list.Add(v);
            }
            return list.OrderByDescending(v => v.Ringing)
                       .ThenBy(v => v.When)
                       .ThenBy(v => v.TimerRemaining)
                       .ToList();
        }

        public static string FormatSpan(TimeSpan t, bool seconds)
        {
            if (t.TotalSeconds < 0) t = TimeSpan.Zero;
            if (seconds)
                return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                         : string.Format("{0:00}:{1:00}", t.Minutes, t.Seconds);
            if (t.TotalDays >= 1) return (int)t.TotalDays + "일 " + t.Hours + "시간 후";
            if (t.TotalHours >= 1) return (int)t.TotalHours + "시간 " + t.Minutes + "분 후";
            if (t.TotalMinutes >= 1) return (int)Math.Ceiling(t.TotalMinutes) + "분 후";
            return "곧";
        }

        private static string T12(string hhmm) => TryParseTime(hhmm, out var t) ? TimeInput.Format12(t) : hhmm;

        /// <summary>설정 목록용 한 줄 설명</summary>
        public static string Describe(AlarmDef a)
        {
            if (a.Kind == AlarmDef.KindTimer)
            {
                string s = "타이머 " + (a.UseEt ? "ET " : "") + FormatSpan(TimeSpan.FromSeconds(a.DurationSec), true);
                if (a.TimerRepeat) s += a.TimerRepeatTimes > 0 ? " · " + a.TimerRepeatTimes + "회 반복" : " · 계속 반복";
                return s;
            }
            if (a.UseEt)
                return "ET " + T12(a.Time) + " 매 ET일" + (a.RepeatEveryMin > 0 ? " · ET " + a.RepeatEveryMin + "분마다" + (a.RepeatTimes > 0 ? " " + a.RepeatTimes + "회" : "") : "");
            string days;
            if (a.OnceDate) days = a.Date;
            else if (a.Days.Count == 7) days = "매일";
            else if (a.Days.Count == 0) days = "요일 없음";
            else days = string.Join("", a.Days.OrderBy(d => (d + 6) % 7).Select(d => "일월화수목금토"[d]));
            string r = a.RepeatEveryMin > 0 ? " · " + a.RepeatEveryMin + "분마다" + (a.RepeatTimes > 0 ? " " + a.RepeatTimes + "회" : "") : "";
            return T12(a.Time) + " " + days + r;
        }
    }
}
