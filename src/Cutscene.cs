using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Advanced_Combat_Tracker;

namespace FFTodo
{
    /// <summary>
    /// 컷신 감지. OverlayPlugin 이 게임 패킷에서 읽어 주는 '온라인 상태' 변경 이벤트를 같이 받는다.
    /// 내 캐릭터의 상태가 15(컷신 감상 중)이면 컷신 중으로 본다. (OverlayPlugin 의 '컷신 중 오버레이 숨기기'와 같은 방식)
    /// OverlayPlugin 내부 구조에 기대므로, 찾지 못하면 조용히 비활성 상태로 남는다.
    /// </summary>
    public class CutsceneWatcher
    {
        public const uint StatusViewingCutscene = 15;

        /// <summary>UI 스레드에서 호출됨</summary>
        public event Action Changed;
        public bool InCutscene { get; private set; }
        public bool Attached { get; private set; }
        public string StatusText { get; private set; } = "오버레이 플러그인 연결 대기 중";

        private Control ui;
        private Timer retry;
        private int tries;
        private object parser;
        private EventInfo ev;
        private Delegate handler;
        private PropertyInfo pTarget, pStatus;
        private Func<uint> getPlayerId = () => 0;

        public void Start(Control uiInvoker)
        {
            ui = uiInvoker;
            // OverlayPlugin 은 ACT 시작 후 조금 늦게 초기화되므로 몇 분간 재시도
            retry = new Timer { Interval = 3000 };
            retry.Tick += (s, e) =>
            {
                tries++;
                bool ok = false;
                try { ok = TryAttachOverlayPlugin(); } catch (Exception ex) { StatusText = "연결 실패: " + ex.Message; }
                if (ok || tries >= 100)
                {
                    retry.Stop();
                    if (!ok && !Attached) StatusText = "오버레이 플러그인을 찾지 못함 (컷신 감지 꺼짐)";
                    Changed?.Invoke();
                }
            };
            retry.Start();
        }

        public void Stop()
        {
            retry?.Stop(); retry?.Dispose(); retry = null;
            try { if (parser != null && ev != null && handler != null) ev.RemoveEventHandler(parser, handler); } catch { }
            parser = null; handler = null; Attached = false;
        }

        /// <summary>단축키 등으로 수동 해제 (감지가 꼬였을 때 대비)</summary>
        public void Clear()
        {
            if (!InCutscene) return;
            InCutscene = false; Changed?.Invoke();
        }

        private static object Field(object o, string name)
        {
            if (o == null) return null;
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(o);
                var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (p != null) return p.GetValue(o, null);
            }
            return null;
        }

        private bool TryAttachOverlayPlugin()
        {
            if (Attached) return true;
            foreach (var pd in ActGlobals.oFormActMain.ActPlugins)
            {
                var loader = pd?.pluginObj;
                if (loader == null || loader.GetType().FullName != "RainbowMage.OverlayPlugin.PluginLoader") continue;

                var main = Field(loader, "pluginMain");
                var container = Field(main, "_container") ?? Field(loader, "Container");
                if (main == null || container == null) { StatusText = "오버레이 플러그인 초기화 대기 중"; return false; }

                var asm = main.GetType().Assembly;
                var parserType = asm.GetType("RainbowMage.OverlayPlugin.NetworkProcessors.NetworkParser");
                var repoType = asm.GetType("RainbowMage.OverlayPlugin.FFXIVRepository");
                var resolve = container.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(m => m.Name == "Resolve" && !m.IsGenericMethod && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Type));
                if (parserType == null || repoType == null || resolve == null) { StatusText = "지원하지 않는 오버레이 플러그인 버전"; return true; }

                object p, repo;
                try { p = resolve.Invoke(container, new object[] { parserType }); repo = resolve.Invoke(container, new object[] { repoType }); }
                catch { StatusText = "오버레이 플러그인 초기화 대기 중"; return false; }

                var getPid = repoType.GetMethod("GetPlayerID", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                Func<uint> pid = () => { try { return Convert.ToUInt32(getPid?.Invoke(repo, null) ?? 0u); } catch { return 0; } };
                if (!AttachParser(p, pid)) { StatusText = "지원하지 않는 오버레이 플러그인 버전"; return true; }
                return true;
            }
            StatusText = "오버레이 플러그인 없음 (컷신 감지 꺼짐)";
            return tries >= 5; // 플러그인 로드 순서 때문에 잠깐 기다려 본 뒤 포기
        }

        /// <summary>NetworkParser 객체의 OnOnlineStatusChanged 이벤트에 연결 (테스트에서도 사용)</summary>
        public bool AttachParser(object networkParser, Func<uint> playerId)
        {
            if (networkParser == null) return false;
            var e = networkParser.GetType().GetEvent("OnOnlineStatusChanged", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (e == null || !e.EventHandlerType.IsGenericType) return false;
            var argsType = e.EventHandlerType.GetGenericArguments()[0];
            pTarget = argsType.GetProperty("Target"); pStatus = argsType.GetProperty("Status");
            if (pTarget == null || pStatus == null) return false;
            var mi = typeof(CutsceneWatcher).GetMethod(nameof(OnStatus), BindingFlags.Instance | BindingFlags.NonPublic).MakeGenericMethod(argsType);
            handler = Delegate.CreateDelegate(e.EventHandlerType, this, mi);
            e.AddEventHandler(networkParser, handler);
            parser = networkParser; ev = e; getPlayerId = playerId ?? (() => 0);
            Attached = true;
            StatusText = "오버레이 플러그인 연결됨";
            return true;
        }

        // 네트워크 스레드에서 호출됨
        private void OnStatus<T>(object sender, T args)
        {
            uint target, status;
            try { target = Convert.ToUInt32(pTarget.GetValue(args, null)); status = Convert.ToUInt32(pStatus.GetValue(args, null)); }
            catch { return; }
            var u = ui;
            if (u != null && !u.IsDisposed && u.IsHandleCreated) u.BeginInvoke((Action)(() => Apply(target, status)));
            else Apply(target, status);
        }

        private void Apply(uint target, uint status)
        {
            uint me = getPlayerId();
            if (me == 0 || target != me) return; // 다른 사람의 상태 변경은 무시
            bool c = status == StatusViewingCutscene;
            if (c == InCutscene) return;
            InCutscene = c;
            Changed?.Invoke();
        }
    }
}
