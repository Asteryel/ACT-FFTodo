using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace FFTodo
{
    /// <summary>백업 내보내기 / 가져오기 (HTML 오버레이 v1.x 백업 코드 호환)</summary>
    public static class Backup
    {
        public static string Export(Config cfg) => Util.Json().Serialize(cfg);

        /// <summary>
        /// 백업 문자열을 해석해 새 Config 를 만든다. 오버레이 위치·돌발임무 설정은 current 값을 유지한다.
        /// </summary>
        public static Config Import(string text, Config current)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) throw new Exception("내용이 비어 있습니다.");

            object root;
            try { root = Util.Json().DeserializeObject(text); }
            catch (Exception ex) { throw new Exception("JSON 형식이 아닙니다. (" + ex.Message + ")"); }

            if (!(root is Dictionary<string, object> dict)) throw new Exception("데이터 형식이 올바르지 않습니다.");

            Config result;
            if (dict.ContainsKey("todoData"))
            {
                result = ImportLegacy(dict, current);
            }
            else if (dict.ContainsKey("Todo"))
            {
                result = Util.Json().Deserialize<Config>(text);
                result.Normalize();
                // 위치는 현재 PC 기준 유지
                result.Overlay.X = current.Overlay.X; result.Overlay.Y = current.Overlay.Y;
                result.Overlay.W = current.Overlay.W; result.Overlay.H = current.Overlay.H;
            }
            else throw new Exception("알 수 없는 백업 형식입니다.");

            result.Normalize();
            return result;
        }

        // ---------------- HTML 오버레이(v1.x) 호환 ----------------

        private static Config ImportLegacy(Dictionary<string, object> root, Config current)
        {
            var td = root["todoData"] as Dictionary<string, object> ?? new Dictionary<string, object>();
            var cs = Get(root, "checkState") as Dictionary<string, object> ?? new Dictionary<string, object>();

            var cfg = new Config
            {
                Overlay = Util.Clone(current.Overlay),
                Fate = Util.Clone(current.Fate),
            };

            cfg.Todo.Daily = ToTaskList(Get(td, "daily"));
            cfg.Todo.Weekly = ToTaskList(Get(td, "weekly"));

            var groupIds = new List<string>();
            var counterIds = new List<List<string>>();
            var counterStart = new List<List<int>>();
            if (Get(td, "groups") is IList groups)
            {
                foreach (var go in groups)
                {
                    var gd = go as Dictionary<string, object>;
                    if (gd == null) { groupIds.Add(null); counterIds.Add(new List<string>()); counterStart.Add(new List<int>()); continue; }
                    var g = new TodoGroup
                    {
                        Title = Str(Get(gd, "title")),
                        NoDate = Bool(Get(gd, "noDate")),
                        Start = NormDate(Str(Get(gd, "start"))),
                        End = NormDate(Str(Get(gd, "end"))),
                        Url = Str(Get(gd, "url")),
                        Daily = ToTaskList(Get(gd, "tasks_daily")),
                        Weekly = ToTaskList(Get(gd, "tasks_weekly")),
                        Once = ToTaskList(Get(gd, "tasks_once")),
                    };
                    var ids = new List<string>(); var starts = new List<int>();
                    if (Get(gd, "counters") is IList cl)
                    {
                        foreach (var co in cl)
                        {
                            var cd = co as Dictionary<string, object>;
                            if (cd == null) { ids.Add(null); starts.Add(0); continue; }
                            var c = new CounterDef
                            {
                                Label = Str(Get(cd, "label")),
                                Target = Int(Get(cd, "target")),
                                Steps = Str(Get(cd, "steps")),
                            };
                            g.Counters.Add(c);
                            ids.Add(c.Id); starts.Add(Int(Get(cd, "current")));
                        }
                    }
                    cfg.Todo.Groups.Add(g);
                    groupIds.Add(g.Id); counterIds.Add(ids); counterStart.Add(starts);
                }
            }

            // 카운터 시작값
            for (int gi = 0; gi < groupIds.Count; gi++)
                for (int ci = 0; ci < counterIds[gi].Count; ci++)
                    if (groupIds[gi] != null && counterIds[gi][ci] != null && counterStart[gi][ci] != 0)
                        cfg.State.Counts[Keys.Counter(groupIds[gi], counterIds[gi][ci])] = counterStart[gi][ci];

            // 체크 상태
            var rxGroup = new Regex(@"^(gd|gw|go)_(\d+)_(.*)$", RegexOptions.Singleline);
            var rxCnt = new Regex(@"^cnt_(\d+)_(\d+)$");
            var rxFold = new Regex(@"^fold_group_(\d+)$");
            foreach (var kv in cs)
            {
                string k = kv.Key; object v = kv.Value;
                Match m;
                if (k == "fold_daily") { if (Bool(v)) cfg.State.Folds[Keys.FoldDaily] = true; }
                else if (k == "fold_weekly") { if (Bool(v)) cfg.State.Folds[Keys.FoldWeekly] = true; }
                else if ((m = rxFold.Match(k)).Success)
                {
                    var gid = GidAt(groupIds, m.Groups[1].Value);
                    if (gid != null && Bool(v)) cfg.State.Folds[Keys.FoldGroup(gid)] = true;
                }
                else if ((m = rxCnt.Match(k)).Success)
                {
                    int gi = int.Parse(m.Groups[1].Value), ci = int.Parse(m.Groups[2].Value);
                    if (gi < groupIds.Count && groupIds[gi] != null && ci < counterIds[gi].Count && counterIds[gi][ci] != null)
                        cfg.State.Counts[Keys.Counter(groupIds[gi], counterIds[gi][ci])] = Int(v);
                }
                else if ((m = rxGroup.Match(k)).Success)
                {
                    var gid = GidAt(groupIds, m.Groups[2].Value);
                    if (gid == null || !Bool(v)) continue;
                    var text = StripPrefix(m.Groups[3].Value);
                    switch (m.Groups[1].Value)
                    {
                        case "gd": cfg.State.Checks[Keys.GroupDaily(gid, text)] = true; break;
                        case "gw": cfg.State.Checks[Keys.GroupWeekly(gid, text)] = true; break;
                        case "go": cfg.State.Checks[Keys.GroupOnce(gid, text)] = true; break;
                    }
                }
                else if (k.StartsWith("daily_")) { if (Bool(v)) cfg.State.Checks[Keys.Daily(StripPrefix(k.Substring(6)))] = true; }
                else if (k.StartsWith("weekly_")) { if (Bool(v)) cfg.State.Checks[Keys.Weekly(StripPrefix(k.Substring(7)))] = true; }
            }

            // 표시 설정
            if (Get(td, "autoFold") != null) cfg.Overlay.AutoFold = Bool(Get(td, "autoFold"));
            if (Get(td, "autoFoldSec") != null) { int s = Int(Get(td, "autoFoldSec")); if (s > 0) cfg.Overlay.AutoFoldSec = s; }
            if (Get(td, "useAnimation") != null) cfg.Overlay.Animation = Bool(Get(td, "useAnimation"));
            if (Get(td, "showProgress") != null) cfg.Overlay.ShowProgress = Bool(Get(td, "showProgress"));
            var icon = Str(Get(td, "iconUrl"));
            if (!string.IsNullOrWhiteSpace(icon)) cfg.Overlay.IconPath = icon.Trim();

            cfg.State.LastDailyReset = DateTime.UtcNow.Ticks;
            cfg.State.LastWeeklyReset = DateTime.UtcNow.Ticks;
            cfg.Normalize();
            return cfg;
        }

        private static string StripPrefix(string t) => t.StartsWith("[*] ") ? t.Substring(4) : t;

        private static string GidAt(List<string> ids, string idxStr)
            => int.TryParse(idxStr, out int i) && i >= 0 && i < ids.Count ? ids[i] : null;

        private static string NormDate(string s) => Util.TryParseDate(s, out var d) ? Util.FormatDate(d) : s;

        private static List<TaskItem> ToTaskList(object o)
        {
            var list = new List<TaskItem>();
            if (o is IList l)
                foreach (var x in l)
                {
                    var t = TaskItem.FromLegacy(x as string);
                    if (t != null) list.Add(t);
                }
            return list;
        }

        private static object Get(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? v : null;
        private static string Str(object o) => o == null ? "" : Convert.ToString(o, CultureInfo.InvariantCulture);
        private static bool Bool(object o) => o is bool b ? b : (o is string s && s.Equals("true", StringComparison.OrdinalIgnoreCase));

        private static int Int(object o)
        {
            if (o == null) return 0;
            if (o is int i) return i;
            if (o is decimal m) return (int)m;
            if (o is double d) return (int)d;
            if (o is long l) return (int)l;
            return int.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture).Trim(), out int r) ? r : 0;
        }
    }
}
