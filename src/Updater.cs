using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>
    /// GitHub Releases 기반 업데이트.
    /// 안전장치:
    ///  - 정해진 저장소(Owner/Repo)의 릴리스만 사용, 다운로드 URL 도 그 저장소 경로인지 확인
    ///  - 릴리스에 함께 올린 FFTodo.dll.sha256 과 해시가 일치해야 설치
    ///  - 받은 파일이 이름 'FFTodo' 의 .NET 어셈블리이고 버전이 릴리스 태그와 같은지 확인
    ///  - 사용자가 동의해야만 설치, 실패 시 원래 파일로 되돌림
    /// </summary>
    public static class Updater
    {
        public const string Owner = "Asteryel";
        public const string Repo = "ACT-FFTodo";
        public const string DllName = "FFTodo.dll";
        public static string ReleasesPage => "https://github.com/" + Owner + "/" + Repo + "/releases";
        private static string ApiLatest => "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";
        private static string DownloadPrefix => "https://github.com/" + Owner + "/" + Repo + "/releases/download/";

        public class ReleaseInfo
        {
            public Version Version;
            public string Tag, Notes, DllUrl, ShaUrl, HtmlUrl;
        }

        public static Version Current => Norm(typeof(Updater).Assembly.GetName().Version);

        private static Version Norm(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        /// <summary>요청 하나당 제한 시간 (WebClient 기본값 100초는 너무 김)</summary>
        private class TimeoutWebClient : WebClient
        {
            public int TimeoutMs = 15000;
            protected override WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                if (r != null) r.Timeout = TimeoutMs;
                if (r is HttpWebRequest h) h.ReadWriteTimeout = TimeoutMs;
                return r;
            }
        }

        private static WebClient Client(int timeoutMs = 15000)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new TimeoutWebClient { Encoding = Encoding.UTF8, TimeoutMs = timeoutMs };
            wc.Headers[HttpRequestHeader.UserAgent] = "FFTodo-ACT-Plugin/" + Current;
            return wc;
        }

        /// <summary>최신 릴리스 조회 (백그라운드 스레드에서 호출). 릴리스가 없으면 null</summary>
        public static ReleaseInfo CheckLatest()
        {
            string json;
            using (var wc = Client())
            {
                wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                try { json = wc.DownloadString(ApiLatest); }
                catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }
            }
            var d = Util.Json().DeserializeObject(json) as Dictionary<string, object>;
            if (d == null) throw new Exception("응답 형식이 올바르지 않습니다.");

            var tag = Convert.ToString(d.TryGetValue("tag_name", out var t) ? t : "");
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver)) throw new Exception("버전 태그를 해석할 수 없습니다: " + tag);

            var r = new ReleaseInfo
            {
                Version = Norm(ver),
                Tag = tag,
                Notes = Convert.ToString(d.TryGetValue("body", out var b) ? b : "") ?? "",
                HtmlUrl = Convert.ToString(d.TryGetValue("html_url", out var h) ? h : ReleasesPage),
            };
            if (d.TryGetValue("assets", out var ao) && ao is IList assets)
                foreach (var a in assets)
                {
                    if (!(a is Dictionary<string, object> ad)) continue;
                    var name = Convert.ToString(ad.TryGetValue("name", out var n) ? n : "");
                    var url = Convert.ToString(ad.TryGetValue("browser_download_url", out var u) ? u : "");
                    if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue; // 다른 저장소 URL 거부
                    if (name == DllName) r.DllUrl = url;
                    else if (name == DllName + ".sha256") r.ShaUrl = url;
                }
            return r;
        }

        public static bool IsNewer(ReleaseInfo r) => r != null && r.Version > Current;

        /// <summary>다운로드 → 검증 → 교체 (백그라운드 스레드). 성공 시 설명 문자열 반환, 실패 시 예외</summary>
        public static string Install(ReleaseInfo r, string pluginPath)
        {
            if (r.DllUrl == null || r.ShaUrl == null) throw new Exception("릴리스에 " + DllName + " 또는 해시 파일이 없습니다.");
            if (string.IsNullOrEmpty(pluginPath) || !File.Exists(pluginPath)) throw new Exception("현재 플러그인 파일 위치를 찾을 수 없습니다.");

            string dir = Path.GetDirectoryName(pluginPath);
            string newPath = pluginPath + ".new", oldPath = pluginPath + ".old";
            try { if (File.Exists(newPath)) File.Delete(newPath); } catch { }

            byte[] dll; string shaText;
            using (var wc = Client(120000))
            {
                shaText = wc.DownloadString(r.ShaUrl);
                dll = wc.DownloadData(r.DllUrl);
            }

            // 1) 해시 검증
            var expected = (shaText ?? "").Trim().Split(new[] { ' ', '\t', '\r', '\n', '*' }, StringSplitOptions.RemoveEmptyEntries);
            if (expected.Length == 0 || expected[0].Length != 64) throw new Exception("해시 파일 형식이 올바르지 않습니다.");
            string actual;
            using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(dll)).Replace("-", "");
            if (!string.Equals(actual, expected[0], StringComparison.OrdinalIgnoreCase))
                throw new Exception("다운로드한 파일의 해시가 일치하지 않습니다. 설치를 중단합니다.");

            File.WriteAllBytes(newPath, dll);

            // 2) 어셈블리 검증
            try
            {
                var an = AssemblyName.GetAssemblyName(newPath);
                if (an.Name != "FFTodo") throw new Exception("다른 프로그램 파일입니다 (" + an.Name + ").");
                if (Norm(an.Version) != r.Version) throw new Exception("파일 버전(" + an.Version + ")이 릴리스 버전(" + r.Version + ")과 다릅니다.");
            }
            catch (BadImageFormatException) { TryDelete(newPath); throw new Exception("올바른 플러그인 파일이 아닙니다."); }
            catch { TryDelete(newPath); throw; }

            // 3) 교체: 사용 중인 DLL 은 덮어쓸 수 없지만 이름 변경은 가능
            TryDelete(oldPath);
            File.Move(pluginPath, oldPath);
            try { File.Move(newPath, pluginPath); }
            catch
            {
                try { File.Move(oldPath, pluginPath); } catch { }
                TryDelete(newPath);
                throw;
            }
            return "v" + r.Version + " 설치 완료. ACT 를 다시 시작하면 적용됩니다.";
        }

        /// <summary>이전 업데이트에서 남은 파일 정리 (시작 시)</summary>
        public static void Cleanup(string pluginPath)
        {
            if (string.IsNullOrEmpty(pluginPath)) return;
            TryDelete(pluginPath + ".old");
            TryDelete(pluginPath + ".new");
        }

        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }

    /// <summary>업데이트 확인/설치 흐름 (UI)</summary>
    public class UpdateController
    {
        private readonly Store store;
        private readonly Func<string> pluginPath;
        private readonly Control ui;
        private readonly System.Threading.SynchronizationContext uiContext;
        private bool busy;
        public bool Installed { get; private set; }
        public string LastStatus { get; private set; } = "";
        public Updater.ReleaseInfo Latest { get; private set; }
        public event Action StatusChanged;

        public UpdateController(Store store, Func<string> pluginPath, Control uiThreadControl)
        {
            this.store = store; this.pluginPath = pluginPath; this.ui = uiThreadControl;
            // UI 스레드에서 생성됨. 설정 탭을 한 번도 열지 않아 컨트롤 핸들이 없어도 결과를 전달할 수 있게 함
            uiContext = System.Threading.SynchronizationContext.Current;
        }

        private void SetStatus(string s) { LastStatus = s; StatusChanged?.Invoke(); }

        /// <summary>manual=false 이면 자동 확인(건너뛴 버전은 묻지 않음, 오류는 조용히)</summary>
        public void Check(bool manual)
        {
            if (busy || Installed) return;
            busy = true;
            SetStatus("업데이트 확인 중...");
            var th = new System.Threading.Thread(() =>
            {
                Updater.ReleaseInfo r = null; Exception err = null;
                try { r = Updater.CheckLatest(); } catch (Exception ex) { err = ex; }
                Post(() =>
                {
                    busy = false;
                    store.Cfg.Update.LastCheckUtc = DateTime.UtcNow.Ticks; store.Save();
                    if (err != null) { SetStatus("확인 실패: " + err.Message); if (manual) MessageBox.Show(Owner(), "업데이트 확인에 실패했습니다.\n" + err.Message, "FF Todo"); return; }
                    Latest = r;
                    if (!Updater.IsNewer(r)) { SetStatus("최신 버전입니다 (v" + Updater.Current + ")"); if (manual) MessageBox.Show(Owner(), "최신 버전을 사용 중입니다. (v" + Updater.Current + ")", "FF Todo"); return; }
                    SetStatus("새 버전 v" + r.Version + " 이(가) 있습니다.");
                    if (!manual && store.Cfg.Update.SkippedVersion == r.Version.ToString()) return;
                    Prompt(r);
                });
            }) { IsBackground = true };
            th.Start();
        }

        private void Prompt(Updater.ReleaseInfo r)
        {
            string notes = (r.Notes ?? "").Trim();
            if (notes.Length > 800) notes = notes.Substring(0, 800) + " ...";
            var res = MessageBox.Show(Owner(),
                "FF Todo 새 버전이 있습니다.\n\n현재: v" + Updater.Current + "   →   새 버전: v" + r.Version +
                (notes.Length > 0 ? "\n\n[변경 내용]\n" + notes : "") +
                "\n\n지금 설치할까요?\n\n  예 = 설치     아니요 = 나중에     취소 = 이 버전 건너뛰기",
                "FF Todo 업데이트", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
            if (res == DialogResult.Yes) Install(r);
            else if (res == DialogResult.Cancel) { store.Cfg.Update.SkippedVersion = r.Version.ToString(); store.Save(); SetStatus("v" + r.Version + " 건너뜀 (설정 탭에서 수동 설치 가능)"); }
        }

        public void Install(Updater.ReleaseInfo r)
        {
            if (busy || r == null) return;
            busy = true;
            SetStatus("v" + r.Version + " 다운로드/검증 중...");
            var path = pluginPath();
            var th = new System.Threading.Thread(() =>
            {
                string msg = null; Exception err = null;
                try { msg = Updater.Install(r, path); } catch (Exception ex) { err = ex; }
                Post(() =>
                {
                    busy = false;
                    if (err != null) { SetStatus("설치 실패: " + err.Message); MessageBox.Show(Owner(), "업데이트 설치에 실패했습니다. 기존 버전은 그대로 유지됩니다.\n\n" + err.Message, "FF Todo", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    Installed = true;
                    SetStatus(msg);
                    RestartAct("FF Todo v" + r.Version + " 업데이트가 설치되었습니다.\nACT 를 재시작하면 새 버전이 적용됩니다.");
                });
            }) { IsBackground = true };
            th.Start();
        }

        /// <summary>ACT 자체 재시작 창 표시 ([재시작] / [무시]). 실패하면 직접 재시작하라고 안내</summary>
        public void RestartAct(string info)
        {
            try
            {
                Advanced_Combat_Tracker.ActGlobals.oFormActMain.RestartACT(true, info);
            }
            catch
            {
                MessageBox.Show(Owner(), info + "\n\n(자동 재시작을 할 수 없어 ACT 를 직접 다시 켜 주세요)", "FF Todo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private IWin32Window Owner()
        {
            var f = ui.IsHandleCreated ? ui.FindForm() : null;
            if (f != null && f.Visible) return f;
            try { return Advanced_Combat_Tracker.ActGlobals.oFormActMain; } catch { return null; }
        }

        private void Post(Action a)
        {
            Action safe = () => { try { a(); } catch (Exception ex) { busy = false; SetStatus("오류: " + ex.Message); } };
            try
            {
                if (uiContext != null) { uiContext.Post(_ => safe(), null); return; }
                if (ui.IsHandleCreated && !ui.IsDisposed) { ui.BeginInvoke(safe); return; }
                var main = Advanced_Combat_Tracker.ActGlobals.oFormActMain;
                if (main != null && main.IsHandleCreated) { main.BeginInvoke(safe); return; }
            }
            catch { }
            busy = false; // 전달 실패 시에도 '확인 중' 상태에 갇히지 않게
        }
    }
}
