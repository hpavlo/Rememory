using Rememory.Helper;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Rememory.Hooks
{
    public sealed partial class GlobalMouseHook : IDisposable
    {
        private IntPtr _user32LibraryHandle;
        private IntPtr _windowsMouseHookHandle;
        private NativeHelper.HookProc _mouseHookProc;

        public GlobalMouseHook()
        {
            _user32LibraryHandle = IntPtr.Zero;
            _windowsMouseHookHandle = IntPtr.Zero;
            _mouseHookProc = LowLevelMouseProc;

            _user32LibraryHandle = NativeHelper.LoadLibrary("User32");
            if (_user32LibraryHandle == IntPtr.Zero)
            {
                int errorCode = Marshal.GetLastWin32Error();
                throw new Win32Exception(errorCode, $"Failed to load library 'User32.dll'. Error {errorCode}.");
            }
        }

        public void AddMouseHook()
        {
            if (_windowsMouseHookHandle != IntPtr.Zero) return;
            // WH_MOUSE_LL = 14
            _windowsMouseHookHandle = NativeHelper.SetWindowsHookEx(14, _mouseHookProc, _user32LibraryHandle, 0);
            if (_windowsMouseHookHandle == IntPtr.Zero)
            {
                int errorCode = Marshal.GetLastWin32Error();
                throw new Win32Exception(errorCode, $"Failed to adjust mouse hooks. Error {errorCode}.");
            }
        }

        public void RemoveMouseHook()
        {
            if (_windowsMouseHookHandle != IntPtr.Zero)
            {
                NativeHelper.UnhookWindowsHookEx(_windowsMouseHookHandle);
                _windowsMouseHookHandle = IntPtr.Zero;
            }
        }

        private IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            int wparamTyped = wParam.ToInt32();
            // WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_NCLBUTTONDOWN = 0x00A1, WM_NCRBUTTONDOWN = 0x00A4
            if (nCode >= 0 && (wparamTyped == 0x0201 || wparamTyped == 0x0204 || wparamTyped == 0x00A1 || wparamTyped == 0x00A4))
            {
                var window = App.Current?.ClipboardWindow;
                if (window != null && window.IsVisibleToUser && !window.Pinned)
                {
                    MouseHookStruct mouseStruct = Marshal.PtrToStructure<MouseHookStruct>(lParam);
                    NativeHelper.POINT pt = new() { X = mouseStruct.pt.X, Y = mouseStruct.pt.Y };
                    IntPtr targetHwnd = NativeHelper.WindowFromPoint(pt);

                    NativeHelper.GetWindowThreadProcessId(targetHwnd, out uint targetProcessId);
                    uint currentProcessId = NativeHelper.GetCurrentProcessId();

                    // If click target does not belong to our process (e.g. clicked another app, desktop, taskbar), hide window
                    if (targetProcessId != currentProcessId)
                    {
                        window.DispatcherQueue.TryEnqueue(() =>
                        {
                            if (window.IsVisibleToUser && !window.Pinned)
                                window.HideWindow();
                        });
                    }
                }
            }

            return NativeHelper.CallNextHookEx(_windowsMouseHookHandle, nCode, wParam, lParam);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseHookStruct
        {
            public PointInt32 pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private void Dispose(bool disposing)
        {
            if (disposing)
            {
                RemoveMouseHook();
                _mouseHookProc = null!;
            }

            if (_user32LibraryHandle != IntPtr.Zero)
            {
                NativeHelper.FreeLibrary(_user32LibraryHandle);
                _user32LibraryHandle = IntPtr.Zero;
            }
        }

        ~GlobalMouseHook()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }
}
