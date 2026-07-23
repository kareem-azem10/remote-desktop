using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RemoteDesktop.Native
{
    /// <summary>
    /// Injects remote mouse/keyboard events onto the local machine (the host) using SendInput.
    /// Coordinates arrive in the host screen's pixel space (0..width-1, 0..height-1).
    /// </summary>
    public static class InputInjector
    {
        // Virtual keys that must be flagged as "extended" for correct behaviour.
        private static readonly HashSet<int> Extended = new HashSet<int>
        {
            0x21, // PRIOR (PageUp)
            0x22, // NEXT  (PageDown)
            0x23, // END
            0x24, // HOME
            0x25, // LEFT
            0x26, // UP
            0x27, // RIGHT
            0x28, // DOWN
            0x2D, // INSERT
            0x2E, // DELETE
            0x5B, // LWIN
            0x5C, // RWIN
            0x5D, // APPS
            0x6F, // DIVIDE
            0x90, // NUMLOCK
            0xA3, // RCONTROL
            0xA5, // RMENU (Right Alt)
        };

        private static void Send(Win32.INPUT input)
        {
            var arr = new[] { input };
            Win32.SendInput(1, arr, Marshal.SizeOf<Win32.INPUT>());
        }

        private static (int nx, int ny) Normalize(int x, int y, int screenW, int screenH)
        {
            // Absolute coordinates for the primary screen are 0..65535.
            int nx = (int)((long)x * 65535 / Math.Max(1, screenW - 1));
            int ny = (int)((long)y * 65535 / Math.Max(1, screenH - 1));
            return (Math.Clamp(nx, 0, 65535), Math.Clamp(ny, 0, 65535));
        }

        public static void MouseMove(int x, int y, int screenW, int screenH)
        {
            var (nx, ny) = Normalize(x, y, screenW, screenH);
            Send(new Win32.INPUT
            {
                type = Win32.INPUT_MOUSE,
                U = new Win32.InputUnion
                {
                    mi = new Win32.MOUSEINPUT
                    {
                        dx = nx,
                        dy = ny,
                        dwFlags = Win32.MOUSEEVENTF_MOVE | Win32.MOUSEEVENTF_ABSOLUTE
                    }
                }
            });
        }

        public static void MouseButton(int x, int y, int screenW, int screenH, byte button, bool down)
        {
            // Move first so the click lands exactly where the viewer clicked.
            MouseMove(x, y, screenW, screenH);
            var (nx, ny) = Normalize(x, y, screenW, screenH);

            uint flag = button switch
            {
                0 => down ? Win32.MOUSEEVENTF_LEFTDOWN : Win32.MOUSEEVENTF_LEFTUP,
                1 => down ? Win32.MOUSEEVENTF_RIGHTDOWN : Win32.MOUSEEVENTF_RIGHTUP,
                2 => down ? Win32.MOUSEEVENTF_MIDDLEDOWN : Win32.MOUSEEVENTF_MIDDLEUP,
                _ => 0u
            };
            if (flag == 0) return;

            Send(new Win32.INPUT
            {
                type = Win32.INPUT_MOUSE,
                U = new Win32.InputUnion
                {
                    mi = new Win32.MOUSEINPUT
                    {
                        dx = nx,
                        dy = ny,
                        dwFlags = Win32.MOUSEEVENTF_ABSOLUTE | flag
                    }
                }
            });
        }

        public static void MouseWheel(int x, int y, int screenW, int screenH, int delta)
        {
            var (nx, ny) = Normalize(x, y, screenW, screenH);
            Send(new Win32.INPUT
            {
                type = Win32.INPUT_MOUSE,
                U = new Win32.InputUnion
                {
                    mi = new Win32.MOUSEINPUT
                    {
                        dx = nx,
                        dy = ny,
                        mouseData = unchecked((uint)delta),
                        dwFlags = Win32.MOUSEEVENTF_ABSOLUTE | Win32.MOUSEEVENTF_WHEEL
                    }
                }
            });
        }

        public static void Key(int vk, bool down)
        {
            if (vk <= 0 || vk > 0xFE) return;

            ushort scan = (ushort)Win32.MapVirtualKey((uint)vk, 0);
            uint flags = Win32.KEYEVENTF_SCANCODE;
            if (Extended.Contains(vk))
                flags |= Win32.KEYEVENTF_EXTENDEDKEY;
            if (!down)
                flags |= Win32.KEYEVENTF_KEYUP;

            // Some keys (rare) have no scancode; fall back to virtual-key injection.
            if (scan == 0)
            {
                flags = down ? 0 : Win32.KEYEVENTF_KEYUP;
                Send(new Win32.INPUT
                {
                    type = Win32.INPUT_KEYBOARD,
                    U = new Win32.InputUnion
                    {
                        ki = new Win32.KEYBDINPUT { wVk = (ushort)vk, wScan = 0, dwFlags = flags }
                    }
                });
                return;
            }

            Send(new Win32.INPUT
            {
                type = Win32.INPUT_KEYBOARD,
                U = new Win32.InputUnion
                {
                    ki = new Win32.KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = flags }
                }
            });
        }
    }
}
