// <copyright file="Native.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace AutoAim
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>
    ///     Minimal user32 wrappers used to read and move the mouse cursor.
    /// </summary>
    internal static class Native
    {
        private const uint InputMouse = 0;
        private const uint MouseEventMove = 0x0001;
        private const uint MouseEventVirtualDesk = 0x4000;
        private const uint MouseEventAbsolute = 0x8000;

        private const int SmXVirtualScreen = 76;
        private const int SmYVirtualScreen = 77;
        private const int SmCxVirtualScreen = 78;
        private const int SmCyVirtualScreen = 79;

        /// <summary>
        ///     Gets the current cursor position in screen pixels.
        /// </summary>
        /// <param name="x">horizontal position.</param>
        /// <param name="y">vertical position.</param>
        /// <returns>true when the position could be read.</returns>
        internal static bool TryGetCursor(out int x, out int y)
        {
            if (GetCursorPos(out var point))
            {
                x = point.X;
                y = point.Y;
                return true;
            }

            x = 0;
            y = 0;
            return false;
        }

        /// <summary>
        ///     Moves the cursor to the given position in screen pixels (virtual desktop coordinates).
        /// </summary>
        /// <param name="x">horizontal position.</param>
        /// <param name="y">vertical position.</param>
        /// <returns>true when the input was accepted by the system.</returns>
        internal static bool MoveCursor(int x, int y)
        {
            var left = GetSystemMetrics(SmXVirtualScreen);
            var top = GetSystemMetrics(SmYVirtualScreen);
            var width = Math.Max(2, GetSystemMetrics(SmCxVirtualScreen));
            var height = Math.Max(2, GetSystemMetrics(SmCyVirtualScreen));

            var nx = (int)Math.Round((x - left) * 65535.0 / (width - 1));
            var ny = (int)Math.Round((y - top) * 65535.0 / (height - 1));
            var inputs = new[]
            {
                new Input
                {
                    Type = InputMouse,
                    Mouse = new MouseInput
                    {
                        Dx = Math.Clamp(nx, 0, 65535),
                        Dy = Math.Clamp(ny, 0, 65535),
                        Flags = MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk,
                    },
                },
            };

            return SendInput(1, inputs, Marshal.SizeOf<Input>()) == 1;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Point point);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint inputCount, Input[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public MouseInput Mouse;
        }
    }
}
