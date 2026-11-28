using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;

namespace FFTodo
{
    public class FateInfo
    {
        public uint Id;
        public int Progress;
        public DateTime AddedAt = DateTime.MinValue;
        public bool IsNew => (DateTime.Now - AddedAt).TotalSeconds < 15;
        public string Name => FateNames.Display(Id);
        public int Level => FateNames.Level(Id);
    }

    /// <summary>
    /// OverlayPlugin(ngld) 이 남기는 FateDirector(258, 0x102) 로그 라인을 읽어
    /// 현재 지역의 돌발임무 생성/진행/종료를 추적한다.
    ///   네트워크 로그 형식: 258|시각|Add|0000|0000077D|00000000|...
    ///   ACT 파싱 형식    : [시각] FateDirector 102:Add:0000:0000077D:00000000:...
    /// </summary>
    public class FateWatcher
    {
        public const int TypeFate = 258;
        public const int TypeZone = 1;

        private static readonly Regex RxFate = new Regex(
            @"(?:^|[|: ])(Add|Remove|Update)[|:]([0-9A-Fa-f]{1,4})[|:]([0-9A-Fa-f]{1,8})[|:]([0-9A-Fa-f]{1,8})",
            RegexOptions.Compiled);

        public readonly Dictionary<uint, FateInfo> Active = new Dictionary<uint, FateInfo>();
        public string Zone { get; private set; } = "";
        public string LastEvent { get; private set; } = "(아직 없음)";
        public int TotalAdds { get; private set; }

        /// <summary>최근 감지/알림 기록 (최신이 앞)</summary>
        public readonly List<string> History = new List<string>();

        public event Action Changed;
        public event Action<FateInfo> FateAdded;
        /// <summary>'희망 잃은 소녀/자' 출현 (이름)</summary>
        public event Action<string> ForlornSpawned;

        public const int TypeAddCombatant = 3;
        /// <summary>BNpcName: 6737 = 희망 잃은 소녀 (The Forlorn Maiden), 6738 = The Forlorn</summary>
        private static readonly HashSet<string> ForlornNameIds = new HashSet<string> { "6737", "6738" };
        private readonly HashSet<string> seenForlorn = new HashSet<string>();
        public DateTime LastForlorn { get; private set; } = DateTime.MinValue;

        /// <summary>백그라운드 스레드용 빠른 필터: 희망 잃은 소녀 AddCombatant 줄인가</summary>
        public static bool IsForlornCandidate(string line)
            => line != null && (line.Contains("희망 잃은") || line.Contains("|6737|") || line.Contains("|6738|") || line.Contains(":6737:") || line.Contains(":6738:"))
               && (line.StartsWith("03|") || line.Contains(" 03:"));

        /// <summary>
        /// AddCombatant 줄 처리
        ///   네트워크 형식: 03|시각|4002010C|희망 잃은 소녀|00|63|0000|00||6737|7586|...
        ///   ACT 파싱 형식: [시각] AddCombatant 03:4002010C:희망 잃은 소녀:00:3F:0000:00::6737:7586:...
        /// </summary>
        public void HandleCombatant(string line)
        {
            string[] f;
            if (line.StartsWith("03|")) f = line.Split('|').Skip(2).ToArray();
            else
            {
                int i = line.IndexOf(" 03:", StringComparison.Ordinal);
                if (i < 0) return;
                f = line.Substring(i + 4).Split(':');
            }
            // f: [0]=id [1]=name [2]=job [3]=level [4]=owner [5]=world [6]=worldName [7]=npcNameId [8]=npcBaseId
            if (f.Length < 8) return;
            string actor = f[0], name = f[1], nameId = f[7];
            bool match = ForlornNameIds.Contains(nameId) || name.StartsWith("희망 잃은");
            if (!match) return;
            if (!seenForlorn.Add(actor)) return; // 시야에서 나갔다 들어온 경우 중복 알림 방지
            LastForlorn = DateTime.Now;
            ForlornSpawned?.Invoke(string.IsNullOrEmpty(name) ? "희망 잃은 소녀" : name);
            Changed?.Invoke();
        }

        public void Log(string msg)
        {
            History.Insert(0, DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + msg);
            if (History.Count > 100) History.RemoveAt(History.Count - 1);
            Changed?.Invoke();
        }

        /// <summary>백그라운드 스레드에서 빠르게 거르기 위한 사전 필터</summary>
        public static bool IsRelevant(int type, string line)
        {
            if (type == TypeFate || type == TypeZone) return true;
            if (line == null) return false;
            return line.StartsWith("258|") || line.StartsWith("01|") || line.Contains("FateDirector") || line.Contains("] Territory ") || line.Contains("] ChangeZone ");
        }

        private static bool IsZoneLine(int type, string line)
            => type == TypeZone || line.StartsWith("01|") || line.Contains("] Territory 01:") || line.Contains("] ChangeZone 01:");

        private static bool IsFateLine(int type, string line)
            => type == TypeFate || line.StartsWith("258|") || line.Contains("FateDirector");

        /// <summary>UI 스레드에서 호출</summary>
        public void HandleLine(int type, string line, string currentZone)
        {
            if (line == null) return;
            if (IsZoneLine(type, line) && !IsFateLine(type, line))
            {
                ZoneChanged(currentZone);
                return;
            }
            if (!IsFateLine(type, line)) return;

            var m = RxFate.Match(line);
            if (!m.Success) return;
            string cat = m.Groups[1].Value;
            uint id = uint.Parse(m.Groups[3].Value, NumberStyles.HexNumber);
            int progress = (int)Math.Min(100u, uint.Parse(m.Groups[4].Value, NumberStyles.HexNumber));
            if (id == 0) return;

            if (!string.IsNullOrEmpty(currentZone)) Zone = currentZone;

            switch (cat)
            {
                case "Add":
                    if (!Active.TryGetValue(id, out var f))
                    {
                        f = new FateInfo { Id = id };
                        Active[id] = f;
                    }
                    f.AddedAt = DateTime.Now;
                    f.Progress = progress;
                    TotalAdds++;
                    LastEvent = DateTime.Now.ToString("HH:mm:ss") + "  발생: " + f.Name;
                    FateAdded?.Invoke(f);
                    break;
                case "Update":
                    if (!Active.TryGetValue(id, out var u))
                    {
                        // 지역 진입 시 이미 진행중인 돌발임무 (알림 X)
                        u = new FateInfo { Id = id };
                        Active[id] = u;
                    }
                    u.Progress = progress;
                    break;
                case "Remove":
                    if (Active.Remove(id))
                        LastEvent = DateTime.Now.ToString("HH:mm:ss") + "  종료: " + FateNames.Display(id);
                    break;
            }
            Changed?.Invoke();
        }

        public void ZoneChanged(string zone)
        {
            Zone = zone ?? "";
            Active.Clear();
            seenForlorn.Clear();
            Changed?.Invoke();
        }

        public List<FateInfo> Snapshot() => Active.Values.OrderByDescending(f => f.AddedAt).ThenBy(f => f.Id).ToList();
    }

    /// <summary>알림음 재생 (자체 볼륨 조절)</summary>
    public class AlertPlayer : IDisposable
    {
        private DateTime lastAlert = DateTime.MinValue;
        private readonly List<System.Windows.Media.MediaPlayer> players = new List<System.Windows.Media.MediaPlayer>();
        private string chimePath;
        private SpeechSynthesizer synth;
        private bool synthChecked;

        /// <summary>알림을 재생하고 결과 설명을 돌려준다</summary>
        public string OnFate(FateSettings s, string fateName, Action<string> actTts, bool ignoreCooldown = false)
        {
            if (!ignoreCooldown && (DateTime.Now - lastAlert).TotalSeconds < Math.Max(0, s.CooldownSec))
                return "생략 (연속 알림 방지 " + s.CooldownSec + "초)";
            lastAlert = DateTime.Now;

            var parts = new List<string>();
            try
            {
                if (!string.IsNullOrWhiteSpace(s.WavPath) && File.Exists(s.WavPath))
                {
                    PlayFile(s.WavPath, s.Volume);
                    parts.Add("소리 파일 재생 (" + s.Volume + "%)");
                }
                else if (s.Chime)
                {
                    PlayFile(GetChimePath(), s.Volume);
                    parts.Add("알림음 재생 (" + s.Volume + "%)");
                }
            }
            catch (Exception ex) { parts.Add("소리 재생 실패: " + ex.Message); }

            try
            {
                if (s.UseTts)
                {
                    string text = (s.TtsText ?? "").Trim();
                    if (s.TtsReadName && !string.IsNullOrEmpty(fateName)) text = (text.Length > 0 ? text + ", " : "") + fateName;
                    if (text.Length > 0)
                    {
                        if (Speak(text, s.TtsVolume)) parts.Add("TTS");
                        else { actTts(text); parts.Add("TTS(ACT)"); }
                    }
                }
            }
            catch (Exception ex) { parts.Add("TTS 실패: " + ex.Message); }

            return parts.Count == 0 ? "재생할 소리가 설정되지 않음" : string.Join(", ", parts);
        }

        /// <summary>희망 잃은 소녀 알림 (연속 알림 방지 무시)</summary>
        public string OnForlorn(FateSettings s, string name, Action<string> actTts)
        {
            var parts = new List<string>();
            try
            {
                if (!string.IsNullOrWhiteSpace(s.ForlornWavPath) && File.Exists(s.ForlornWavPath))
                {
                    PlayFile(s.ForlornWavPath, s.ForlornVolume);
                    parts.Add("전용 소리 재생 (" + s.ForlornVolume + "%)");
                }
                else if (!string.IsNullOrWhiteSpace(s.WavPath) && File.Exists(s.WavPath))
                {
                    PlayFile(s.WavPath, s.ForlornVolume);
                    DelayedPlay(s.WavPath, s.ForlornVolume, 600);
                    parts.Add("소리 파일 2회 재생 (" + s.ForlornVolume + "%)");
                }
                else
                {
                    var c = GetChimePath();
                    PlayFile(c, s.ForlornVolume);
                    DelayedPlay(c, s.ForlornVolume, 450);
                    parts.Add("알림음 2회 재생 (" + s.ForlornVolume + "%)");
                }
            }
            catch (Exception ex) { parts.Add("소리 재생 실패: " + ex.Message); }

            try
            {
                if (s.UseTts && !string.IsNullOrWhiteSpace(s.ForlornTtsText))
                {
                    if (Speak(s.ForlornTtsText.Trim(), s.TtsVolume)) parts.Add("TTS");
                    else { actTts(s.ForlornTtsText.Trim()); parts.Add("TTS(ACT)"); }
                }
            }
            catch (Exception ex) { parts.Add("TTS 실패: " + ex.Message); }
            return string.Join(", ", parts);
        }

        private void DelayedPlay(string path, int volume, int ms)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (o, e) => { t.Stop(); t.Dispose(); try { PlayFile(path, volume); } catch { } };
            t.Start();
        }

        private void PlayFile(string path, int volume)
        {
            // 재생이 끝난 플레이어 정리
            players.RemoveAll(p =>
            {
                bool done = p.NaturalDuration.HasTimeSpan && p.Position >= p.NaturalDuration.TimeSpan;
                if (done) p.Close();
                return done;
            });
            while (players.Count > 4) { players[0].Close(); players.RemoveAt(0); }

            var mp = new System.Windows.Media.MediaPlayer();
            mp.Volume = Math.Max(0, Math.Min(100, volume)) / 100.0;
            mp.Open(new Uri(Path.GetFullPath(path)));
            mp.Play();
            players.Add(mp);
        }

        private bool Speak(string text, int volume)
        {
            if (!synthChecked)
            {
                synthChecked = true;
                try
                {
                    var s = new SpeechSynthesizer();
                    var ko = s.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("ko", StringComparison.OrdinalIgnoreCase));
                    if (ko != null) { s.SelectVoice(ko.VoiceInfo.Name); s.SetOutputToDefaultAudioDevice(); synth = s; }
                    else s.Dispose();
                }
                catch { synth = null; }
            }
            if (synth == null) return false;
            synth.SpeakAsyncCancelAll();
            synth.Volume = Math.Max(0, Math.Min(100, volume));
            synth.SpeakAsync(text);
            return true;
        }

        private string GetChimePath()
        {
            if (chimePath != null && File.Exists(chimePath)) return chimePath;
            chimePath = Path.Combine(Path.GetTempPath(), "FFTodo_chime_v2.wav");
            File.WriteAllBytes(chimePath, BuildChimeWav());
            return chimePath;
        }

        /// <summary>"띵-동" 2음 차임을 16bit mono WAV 로 합성</summary>
        private static byte[] BuildChimeWav()
        {
            const int rate = 44100;
            var notes = new[] { (freq: 1318.5, start: 0.0, len: 0.55), (freq: 1760.0, start: 0.16, len: 0.75) };
            double total = notes.Max(n => n.start + n.len);
            int samples = (int)(rate * total);
            var pcm = new short[samples];
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate, v = 0;
                foreach (var n in notes)
                {
                    double lt = t - n.start;
                    if (lt < 0 || lt > n.len) continue;
                    double attack = Math.Min(1.0, lt / 0.005);
                    double env = attack * Math.Exp(-lt * 6.0);
                    v += env * (Math.Sin(2 * Math.PI * n.freq * lt) + 0.3 * Math.Sin(2 * Math.PI * n.freq * 2 * lt));
                }
                pcm[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v * 0.5 * short.MaxValue));
            }

            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            int dataLen = samples * 2;
            w.Write("RIFF".ToCharArray()); w.Write(36 + dataLen); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(dataLen);
            foreach (var s in pcm) w.Write(s);
            w.Flush();
            return ms.ToArray();
        }

        public void Dispose()
        {
            foreach (var p in players) try { p.Close(); } catch { }
            players.Clear();
            try { synth?.Dispose(); } catch { }
        }
    }
}
