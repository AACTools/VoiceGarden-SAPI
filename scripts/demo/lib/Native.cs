// Native calls for the VoiceGarden demo scripts (compiled at run time with Add-Type).
//
// Deliberately plain C# 5: Windows PowerShell 5.1 compiles Add-Type sources with
// its built-in CodeDom compiler, which does not understand newer syntax.
//
//   input   : IsDesktopUnlocked, MovePointer, Click, TypeText, PressKeys
//   windows : WindowsOfProcess, ClientRectangle, SetForeground, MoveWindow
//   capture : PrintWindow (into a Graphics you provide; the caller crops/saves)

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace VoiceGarden.Demo
{
    public static class Native
    {
        // ---------------------------------------------------------------- structs
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        // INPUT is { DWORD type; union { MOUSEINPUT, KEYBDINPUT, HARDWAREINPUT } }.
        // The union is spelled as a struct with both members at offset 0, inside a
        // sequential wrapper, so the runtime puts it at offset 8 on x64 (4 on x86).
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int Dx; public int Dy; public uint MouseData; public uint Flags; public uint Time; public UIntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort Vk; public ushort Scan; public uint Flags; public uint Time; public UIntPtr Extra; }

        [StructLayout(LayoutKind.Explicit)]
        struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT Mi; [FieldOffset(0)] public KEYBDINPUT Ki; }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint Type; public INPUTUNION U; }

        public sealed class WindowInfo
        {
            public IntPtr Handle; public uint ProcessId; public string ClassName = ""; public string Title = "";
            public RECT Rect; public bool Visible; public bool Minimized;
        }

        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        // ---------------------------------------------------------------- imports
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr proc, uint flags, StringBuilder name, ref int size);

        const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;
        const uint KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
        const uint PW_RENDERFULLCONTENT = 0x00000002;

        static void Send(INPUT[] inputs)
        {
            // Wake the display and let the queue drain between gestures.
            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))) != (uint)inputs.Length)
                throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
        }

        static INPUT Mouse(uint flags, int dx, int dy)
        {
            INPUT i = new INPUT(); i.Type = INPUT_MOUSE;
            i.U.Mi.Dx = dx; i.U.Mi.Dy = dy; i.U.Mi.Flags = flags;
            return i;
        }

        static INPUT Key(ushort vk, ushort scan, uint flags)
        {
            INPUT i = new INPUT(); i.Type = INPUT_KEYBOARD;
            i.U.Ki.Vk = vk; i.U.Ki.Scan = scan; i.U.Ki.Flags = flags;
            return i;
        }

        // ---------------------------------------------------------------- desktop
        /// <summary>False when the workstation is locked: input injection and
        /// screen capture both need the interactive desktop.
        ///
        /// The foreground window belongs to LockApp.exe (the lock screen) or
        /// LogonUI.exe (the sign-in prompt) while the machine is locked.
        /// (The input desktop's name is no use here: on current Windows 11
        /// builds it stays "Default" behind the lock screen.)</summary>
        public static bool IsDesktopUnlocked()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid; GetWindowThreadProcessId(fg, out pid);
            if (pid == 0) return false;
            IntPtr proc = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (proc == IntPtr.Zero) return true;            // cannot tell: do not block on it
            StringBuilder sb = new StringBuilder(512); int size = 512;
            bool ok = QueryFullProcessImageName(proc, 0, sb, ref size);
            CloseHandle(proc);
            if (!ok) return true;
            string exe = System.IO.Path.GetFileName(sb.ToString());
            return !exe.Equals("LockApp.exe", StringComparison.OrdinalIgnoreCase)
                && !exe.Equals("LogonUI.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Coordinates from here on are physical pixels on every monitor.</summary>
        public static void UsePhysicalPixels()
        {
            try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }   // per-monitor v2, Windows 10 1703+
        }

        public static bool Sleep(int ms) { System.Threading.Thread.Sleep(ms); return true; }

        // ---------------------------------------------------------------- input
        public static POINT Pointer()
        {
            POINT p; GetCursorPos(out p); return p;
        }

        /// <summary>Moves the pointer in a short eased glide, so the recording
        /// shows it travel to the control instead of jumping.</summary>
        public static void MovePointer(int x, int y, int durationMs)
        {
            POINT from; GetCursorPos(out from);
            if (durationMs <= 0) { SetCursorPos(x, y); return; }
            int steps = Math.Max(2, durationMs / 12);
            for (int s = 1; s <= steps; s++)
            {
                double t = (double)s / steps;
                double e = 0.5 - 0.5 * Math.Cos(Math.PI * t);   // ease in-out
                SetCursorPos(from.X + (int)Math.Round((x - from.X) * e), from.Y + (int)Math.Round((y - from.Y) * e));
                System.Threading.Thread.Sleep(durationMs / steps);
            }
            SetCursorPos(x, y);
        }

        public static void Click(int x, int y, int travelMs)
        {
            MovePointer(x, y, travelMs);
            System.Threading.Thread.Sleep(120);                 // let the hover state paint
            Send(new INPUT[] { Mouse(MOUSEEVENTF_LEFTDOWN, 0, 0) });
            System.Threading.Thread.Sleep(70);
            Send(new INPUT[] { Mouse(MOUSEEVENTF_LEFTUP, 0, 0) });
        }

        /// <summary>Types text as Unicode key events: independent of keyboard
        /// layout, so paths and apostrophes arrive as written.</summary>
        public static void TypeText(string text, int perCharMs)
        {
            foreach (char c in text)
            {
                Send(new INPUT[] { Key(0, c, KEYEVENTF_UNICODE), Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP) });
                if (perCharMs > 0) System.Threading.Thread.Sleep(perCharMs);
            }
        }

        /// <summary>Presses a key combination: down in the order given, up in
        /// reverse. VK codes, e.g. Ctrl+A = PressKeys(0x11, 0x41).</summary>
        public static void PressKeys(params ushort[] vks)
        {
            List<INPUT> downs = new List<INPUT>();
            foreach (ushort vk in vks) downs.Add(Key(vk, 0, 0));
            Send(downs.ToArray());
            System.Threading.Thread.Sleep(40);
            List<INPUT> ups = new List<INPUT>();
            for (int i = vks.Length - 1; i >= 0; i--) ups.Add(Key(vks[i], 0, KEYEVENTF_KEYUP));
            Send(ups.ToArray());
        }

        // ---------------------------------------------------------------- windows
        /// <summary>Top-level windows of a process, largest first: the app's
        /// main window, the console running the CLI demo, a dialog it opened.</summary>
        public static WindowInfo[] WindowsOfProcess(uint processId)
        {
            List<WindowInfo> list = new List<WindowInfo>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr lp)
            {
                uint pid; GetWindowThreadProcessId(hwnd, out pid);
                if (pid != processId || !IsWindow(hwnd)) return true;
                WindowInfo w = new WindowInfo();
                w.Handle = hwnd; w.ProcessId = pid;
                StringBuilder sb = new StringBuilder(256); GetClassName(hwnd, sb, 256); w.ClassName = sb.ToString();
                sb = new StringBuilder(512); GetWindowText(hwnd, sb, 512); w.Title = sb.ToString();
                GetWindowRect(hwnd, out w.Rect);
                w.Visible = IsWindowVisible(hwnd);
                w.Minimized = IsIconic(hwnd);
                list.Add(w);
                return true;
            }, IntPtr.Zero);
            list.Sort(delegate(WindowInfo a, WindowInfo b)
            {
                long aa = (long)(a.Rect.Right - a.Rect.Left) * (a.Rect.Bottom - a.Rect.Top);
                long bb = (long)(b.Rect.Right - b.Rect.Left) * (b.Rect.Bottom - b.Rect.Top);
                return bb.CompareTo(aa);
            });
            return list.ToArray();
        }

        public static RECT ClientRectangle(IntPtr hwnd)
        {
            RECT r; GetClientRect(hwnd, out r);
            POINT origin = new POINT(); ClientToScreen(hwnd, ref origin);
            r.Right = r.Right - r.Left + origin.X; r.Bottom = r.Bottom - r.Top + origin.Y;
            r.Left = origin.X; r.Top = origin.Y;
            return r;
        }

        /// <summary>Brings a window to the front. A window that is already
        /// showing content is left alone content-wise; only focus changes.</summary>
        public static void SetForeground(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 9);            // SW_RESTORE
            SetForegroundWindow(hwnd);
        }

        public static void MoveWindowRect(IntPtr hwnd, int x, int y, int width, int height)
        {
            MoveWindow(hwnd, x, y, width, height, true);
        }

        public static IntPtr Foreground() { return GetForegroundWindow(); }

        public static bool IsForeground(IntPtr hwnd) { return GetForegroundWindow() == hwnd; }

        public static RECT WindowRectangle(IntPtr hwnd)
        {
            RECT r; GetWindowRect(hwnd, out r);
            return r;
        }

        /// <summary>Draws a window (as the compositor shows it) into a device
        /// context. Use it from PowerShell with Graphics.GetHdc().</summary>
        public static bool PrintWindow(IntPtr hwnd, IntPtr hdc)
        {
            return PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
        }
    }
}
