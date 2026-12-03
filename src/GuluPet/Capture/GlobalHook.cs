using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GuluPet.Capture
{
    /// <summary>
    /// 全局输入钩子（低级鼠标/键盘）。滚动截图与录屏需要"在别的程序里滚轮/按键"也能被感知，
    /// 同时**不能吃掉事件**——所以一律返回 CallNextHookEx，只是旁路观察。
    /// </summary>
    public sealed class GlobalHook : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private IntPtr _mouseHook;
        private IntPtr _keyHook;
        private readonly HookProc _mouseProc;   // 必须保持引用，否则会被 GC 回收导致崩溃
        private readonly HookProc _keyProc;

        /// <summary>鼠标滚轮（参数：滚动方向，+1 向上 / -1 向下）。</summary>
        public event Action<int> Wheel;
        /// <summary>键盘按下（参数：虚拟键码，VK_RETURN=13 / VK_ESCAPE=27）。</summary>
        public event Action<int> KeyDown;

        public GlobalHook()
        {
            _mouseProc = MouseProc;
            _keyProc = KeyProc;
        }

        public bool Install()
        {
            try
            {
                var mod = GetModuleHandle(null);
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, mod, 0);
                _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, mod, 0);
                if (_mouseHook == IntPtr.Zero && _keyHook == IntPtr.Zero)
                {
                    Debug.WriteLine("GlobalHook 安装失败: " + Marshal.GetLastWin32Error());
                    return false;
                }
                return true;
            }
            catch { return false; }
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEWHEEL)
                {
                    var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    var h = Wheel;
                    if (h != null) h(delta > 0 ? 1 : -1);
                }
            }
            catch { }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
                {
                    var info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    var h = KeyDown;
                    if (h != null) h((int)info.vkCode);
                }
            }
            catch { }
            return CallNextHookEx(_keyHook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            try { if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook); } catch { }
            try { if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook); } catch { }
            _mouseHook = IntPtr.Zero;
            _keyHook = IntPtr.Zero;
        }
    }
}
