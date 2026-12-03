"""列出属于 GuluPet 进程的顶层窗口（DPI 感知，返回物理像素坐标）。"""
import ctypes
import ctypes.wintypes as wt
import sys

try:
    ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
except Exception:
    pass

user32 = ctypes.windll.user32
EnumWindows = user32.EnumWindows
EnumWindowsProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wt.HWND, wt.LPARAM)


class RECT(ctypes.Structure):
    _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long),
                ("right", ctypes.c_long), ("bottom", ctypes.c_long)]


def get_pid(hwnd):
    pid = wt.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return pid.value


def title(hwnd):
    n = user32.GetWindowTextLengthW(hwnd)
    buf = ctypes.create_unicode_buffer(n + 2)
    user32.GetWindowTextW(hwnd, buf, n + 1)
    return buf.value


def cls(hwnd):
    buf = ctypes.create_unicode_buffer(256)
    user32.GetClassNameW(hwnd, buf, 256)
    return buf.value


def main(argv):
    targets = []
    for pid in argv[1:]:
        targets.append(int(pid))
    if not targets:
        print("usage: dev_windows.py <pid> [pid...]")
        return 2

    rows = []

    def cb(hwnd, lparam):
        pid = get_pid(hwnd)
        if pid in targets:
            r = RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(r))
            vis = bool(user32.IsWindowVisible(hwnd))
            ex = user32.GetWindowLongW(hwnd, -20)
            rows.append((hwnd, pid, vis, ex, r.left, r.top, r.right - r.left, r.bottom - r.top,
                         cls(hwnd), title(hwnd)))
        return True

    EnumWindows(EnumWindowsProc(cb), 0)
    for h, pid, vis, ex, x, y, w, h_, c, t in rows:
        print("hwnd=%-9d pid=%-6d vis=%-5s ex=%08X rect=(%d,%d) %dx%d class=%s title=%r" %
              (h, pid, vis, ex, x, y, w, h_, c, t))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
