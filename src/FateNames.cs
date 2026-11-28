using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace FFTodo
{
    /// <summary>
    /// 돌발임무 ID → 한국어 이름/레벨.
    /// 내장 데이터(res/fates_ko.tsv) + 사용자가 [최신 데이터 받기]로 내려받은 파일(설정 폴더)을 사용.
    /// </summary>
    public static class FateNames
    {
        public const string SourceUrl = "https://raw.githubusercontent.com/Ra-Workspace/ffxiv-datamining-ko/master/csv/Fate.csv";

        private static Dictionary<uint, (int level, string name)> map = new Dictionary<uint, (int, string)>();
        public static string SourceInfo { get; private set; } = "";
        public static int Count => map.Count;
        private static string overridePath;

        public static void Init(string configDir)
        {
            overridePath = Path.Combine(configDir, "FFTodo.fates.tsv");
            map = new Dictionary<uint, (int, string)>();
            try
            {
                using (var s = typeof(FateNames).Assembly.GetManifestResourceStream("FFTodo.fates_ko.tsv"))
                using (var r = new StreamReader(s, Encoding.UTF8))
                    SourceInfo = "내장 데이터 " + Parse(r.ReadToEnd(), map);
            }
            catch { SourceInfo = "내장 데이터 없음"; }

            try
            {
                if (File.Exists(overridePath))
                {
                    var info = Parse(File.ReadAllText(overridePath, Encoding.UTF8), map);
                    SourceInfo = "내려받은 데이터 " + info + " (" + File.GetLastWriteTime(overridePath).ToString("yyyy-MM-dd") + ")";
                }
            }
            catch { }
        }

        /// <summary>tsv 를 읽어 map 에 덮어쓰고 '# source' 줄의 버전 표기를 돌려준다</summary>
        private static string Parse(string tsv, Dictionary<uint, (int, string)> into)
        {
            string ver = "";
            foreach (var raw in tsv.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.StartsWith("#")) { int i = line.IndexOf('('); if (i >= 0) ver = line.Substring(i); continue; }
                var p = line.Split('\t');
                if (p.Length < 3 || !uint.TryParse(p[0], out uint id)) continue;
                int.TryParse(p[1], out int lv);
                into[id] = (lv, p[2]);
            }
            return ver;
        }

        public static string Name(uint id) => map.TryGetValue(id, out var v) ? v.Item2 : null;
        public static int Level(uint id) => map.TryGetValue(id, out var v) ? v.Item1 : 0;

        /// <summary>표시용: "흩어진 기억" / 이름이 없으면 "돌발임무 #77D"</summary>
        public static string Display(uint id) => Name(id) ?? ("돌발임무 #" + id.ToString("X"));

        /// <summary>GitHub 의 한국 클라이언트 데이터에서 최신 목록을 받아 설정 폴더에 저장 (백그라운드 스레드에서 호출)</summary>
        public static int Download()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string csv;
            using (var wc = new WebClient { Encoding = Encoding.UTF8 })
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "FFTodo-ACT-Plugin";
                csv = wc.DownloadString(SourceUrl);
            }
            var rows = Csv.Parse(csv);
            if (rows.Count < 4) throw new Exception("데이터 형식이 예상과 다릅니다.");
            var header = rows[1];
            int ni = header.IndexOf("Name"), li = header.IndexOf("ClassJobLevel");
            if (ni < 0 || li < 0) throw new Exception("Name/ClassJobLevel 열을 찾을 수 없습니다.");

            var sb = new StringBuilder();
            sb.Append("# source: ffxiv-datamining-ko Fate.csv (" + DateTime.Now.ToString("yyyy-MM-dd") + " 다운로드)\n");
            int n = 0;
            foreach (var r in rows.Skip(3))
            {
                if (r.Count <= Math.Max(ni, li) || !uint.TryParse(r[0], out _)) continue;
                var name = r[ni].Replace('\t', ' ').Replace('\n', ' ').Replace("\r", "").Trim();
                if (name.Length == 0) continue;
                sb.Append(r[0]).Append('\t').Append(r[li]).Append('\t').Append(name).Append('\n');
                n++;
            }
            if (n < 100) throw new Exception("받은 데이터가 너무 적습니다 (" + n + "개).");
            Directory.CreateDirectory(Path.GetDirectoryName(overridePath));
            File.WriteAllText(overridePath, sb.ToString(), Encoding.UTF8);
            return n;
        }

        public static void Reload() => Init(Path.GetDirectoryName(overridePath));
    }

    /// <summary>따옴표 포함 CSV 파서</summary>
    internal static class Csv
    {
        public static List<List<string>> Parse(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool q = false;
            int i = 0;
            if (text.Length > 0 && text[0] == '﻿') i = 1;
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (q)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                        else q = false;
                    }
                    else cell.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
                else if (c != '\r') cell.Append(c);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }
    }
}
