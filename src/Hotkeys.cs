using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>
    /// 전역 단축키. 저수준 키보드 훅(WH_KEYBOARD_LL)으로 키를 '엿보기만' 하고 그대로 통과시킨다.
    /// 그래서 OverlayPlugin 오버레이나 게임에 같은 단축키가 있어도 함께 동작한다 (키 하나로 여러 개 토글).
    /// </summary>
    public static class HotkeyHook
    {
        private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;

        private static IntPtr hook = IntPtr.Zero;
        private static LowLevelProc proc; // GC 방지
        private static Control invoker;
        private static readonly Dictionary<string, Func<System.Windows.Forms.Keys>> bindings = new Dictionary<string, Func<System.Windows.Forms.Keys>>();
        private static readonly Dictionary<string, Action> actions = new Dictionary<string, Action>();
        private static int heldVk = -1;

        /// <summary>단축키 입력칸에서 키를 받는 중에는 동작하지 않게</summary>
        public static bool Suspended { get; set; }

        /// <summary>
        /// 입력칸이 키를 받는 중이면 여기로 조합을 넘긴다.
        /// 다른 프로그램(또는 OverlayPlugin)이 RegisterHotKey 로 잡은 조합은 창에 키 입력이 오지 않으므로 훅에서 직접 받는다.
        /// </summary>
        public static HotkeyBox CaptureTarget { get; set; }

        /// <summary>UI 스레드에서 호출</summary>
        public static void Start(Control uiInvoker)
        {
            Stop();
            invoker = uiInvoker;
            proc = HookProc;
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
        }

        public static void Stop()
        {
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            proc = null;
        }

        public static bool Running => hook != IntPtr.Zero;

        /// <summary>getKeys 는 매번 설정값을 읽어 오므로 설정을 바꾸면 바로 반영된다.</summary>
        public static void Register(string id, Func<System.Windows.Forms.Keys> getKeys, Action action)
        {
            bindings[id] = getKeys; actions[id] = action;
        }

        private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int msg = (int)wParam;
                    int vk = Marshal.ReadInt32(lParam);
                    if (msg == WM_KEYUP || msg == WM_SYSKEYUP) { if (vk == heldVk) heldVk = -1; }
                    else if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && !IsModifier(vk) && vk != heldVk)
                    {
                        heldVk = vk; // 키를 누르고 있는 동안 반복 실행 방지
                        var cap = CaptureTarget;
                        if (cap != null && !cap.IsDisposed && cap.IsHandleCreated)
                        {
                            var combo = Combo(vk);
                            cap.BeginInvoke((Action)(() => { try { cap.Take(combo); } catch { } }));
                        }
                        else if (!Suspended) Dispatch(vk);
                    }
                }
            }
            catch { }
            return CallNextHookEx(hook, nCode, wParam, lParam); // 항상 통과
        }

        private static System.Windows.Forms.Keys Combo(int vk)
        {
            var combo = (System.Windows.Forms.Keys)vk;
            if (Down(0x11)) combo |= System.Windows.Forms.Keys.Control;
            if (Down(0x10)) combo |= System.Windows.Forms.Keys.Shift;
            if (Down(0x12)) combo |= System.Windows.Forms.Keys.Alt;
            return combo;
        }

        private static void Dispatch(int vk)
        {
            var combo = Combo(vk);
            foreach (var kv in bindings)
            {
                System.Windows.Forms.Keys k;
                try { k = kv.Value(); } catch { continue; }
                if (k == System.Windows.Forms.Keys.None || k != combo) continue;
                var act = actions[kv.Key];
                var inv = invoker;
                if (inv != null && !inv.IsDisposed && inv.IsHandleCreated) inv.BeginInvoke((Action)(() => { try { act(); } catch { } }));
            }
        }

        public static bool IsModifier(int vk) =>
            vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0xA0 || vk == 0xA1 || vk == 0xA2 || vk == 0xA3 || vk == 0xA4 || vk == 0xA5
            || vk == 0x5B || vk == 0x5C;

        public static string Format(System.Windows.Forms.Keys k)
        {
            if (k == System.Windows.Forms.Keys.None) return "없음";
            var parts = new List<string>();
            if ((k & System.Windows.Forms.Keys.Control) != 0) parts.Add("Ctrl");
            if ((k & System.Windows.Forms.Keys.Shift) != 0) parts.Add("Shift");
            if ((k & System.Windows.Forms.Keys.Alt) != 0) parts.Add("Alt");
            var code = k & System.Windows.Forms.Keys.KeyCode;
            string name;
            if (code >= System.Windows.Forms.Keys.D0 && code <= System.Windows.Forms.Keys.D9) name = ((int)code - (int)System.Windows.Forms.Keys.D0).ToString();
            else if (code >= System.Windows.Forms.Keys.NumPad0 && code <= System.Windows.Forms.Keys.NumPad9) name = "Num" + ((int)code - (int)System.Windows.Forms.Keys.NumPad0);
            else name = code.ToString();
            parts.Add(name);
            return string.Join(" + ", parts);
        }
    }

    /// <summary>단축키 입력칸: 클릭 후 원하는 조합을 누르면 기록. Backspace/Delete 는 지우기.</summary>
    public class HotkeyBox : TextBox
    {
        private System.Windows.Forms.Keys value;
        public event EventHandler ValueChanged;

        public HotkeyBox()
        {
            ReadOnly = true; BackColor = System.Drawing.SystemColors.Window; Width = 160;
            TextAlign = HorizontalAlignment.Center; ShortcutsEnabled = false; Cursor = Cursors.Hand;
            Text = HotkeyHook.Format(value);
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public System.Windows.Forms.Keys Value
        {
            get => value;
            set { this.value = value; Text = HotkeyHook.Format(value); }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e); HotkeyHook.Suspended = true; HotkeyHook.CaptureTarget = this; Text = "키를 누르세요…";
            ImeMode = ImeMode.Disable; // 한글 입력 상태여도 키가 그대로 들어오게
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e); HotkeyHook.Suspended = false;
            if (HotkeyHook.CaptureTarget == this) HotkeyHook.CaptureTarget = null;
            Text = HotkeyHook.Format(value);
        }
        protected override void Dispose(bool disposing)
        {
            if (HotkeyHook.CaptureTarget == this) { HotkeyHook.CaptureTarget = null; HotkeyHook.Suspended = false; }
            base.Dispose(disposing);
        }

        protected override bool ProcessCmdKey(ref Message msg, System.Windows.Forms.Keys keyData)
        {
            // Tab, Enter, 방향키 등도 직접 받는다
            const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
            if (msg.Msg == WM_KEYDOWN || msg.Msg == WM_SYSKEYDOWN)
            {
                if (!HotkeyHook.Running) Take(keyData); // 훅이 있으면 훅에서 받음 (중복 방지)
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal void Take(System.Windows.Forms.Keys keyData)
        {
            if (!Focused) return;
            var code = keyData & System.Windows.Forms.Keys.KeyCode;
            if (HotkeyHook.IsModifier((int)code) || code == System.Windows.Forms.Keys.Menu) return; // 조합 키만 눌린 상태
            if (keyData == System.Windows.Forms.Keys.Back || keyData == System.Windows.Forms.Keys.Delete || keyData == System.Windows.Forms.Keys.Escape)
                value = System.Windows.Forms.Keys.None;
            else
                value = keyData & (System.Windows.Forms.Keys.KeyCode | System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.Alt);
            Text = HotkeyHook.Format(value);
            ValueChanged?.Invoke(this, EventArgs.Empty);
            Parent?.SelectNextControl(this, true, true, true, true); // 포커스를 넘겨 바로 사용 가능하게
        }
    }
}
