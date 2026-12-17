/*
 * First Person Camera for Persona 5 Royal
 * Copyright (C) 2026 Dwnsty
 *
 * This program is free software: you can redistribute it and/or modify it under the terms of the
 * GNU General Public License as published by the Free Software Foundation, either version 3 of the
 * License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without
 * even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU
 * General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License along with this program.
 * If not, see <https://www.gnu.org/licenses/>.
 */

using System.Numerics;
using System.Diagnostics;
using System.Runtime.InteropServices;
using p5rpc.firstpersoncamera.Configuration;

namespace p5rpc.firstpersoncamera
{
    /// <summary>Controller (XInput + the game's own pad data via opengfd) and keyboard input.</summary>
    internal static unsafe class Input
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger, bRightTrigger;
            public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

        /// <summary>When the mod hooks XInputGetState, this points at the unhooked original.</summary>
        public static delegate* unmanaged[Stdcall]<uint, XINPUT_STATE*, uint> OriginalGetState;

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint XInputGetState14(uint idx, out XINPUT_STATE s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint XInputGetState910(uint idx, out XINPUT_STATE s);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        public static bool GetCursor(out POINT p) => GetCursorPos(out p);
        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

        private const ushort XI_BACK = 0x0020, XI_LTHUMB = 0x0040, XI_RTHUMB = 0x0080;
        // opengfd ControllerButton bits (game's own pad representation)
        private const ushort GFD_BACK = 1 << 0, GFD_LTHUMB = 1 << 1, GFD_RTHUMB = 1 << 2;

        private static readonly uint _pid = (uint)Environment.ProcessId;
        private static bool _use910;
        private static bool _xinputBroken;
        private static int _connectedIndex = -1;
        private static int _rescanCooldown;
        private static bool _haveState;
        private static XINPUT_GAMEPAD _state;

        private static uint GetState(uint i, out XINPUT_STATE s)
        {
            if (OriginalGetState != null)
            {
                XINPUT_STATE st;
                uint r = OriginalGetState(i, &st);
                s = st;
                return r;
            }
            return _use910 ? XInputGetState910(i, out s) : XInputGetState14(i, out s);
        }

        /// <summary>Call once per frame. Polling disconnected XInput slots is slow, so we only rescan occasionally.</summary>
        public static void Update()
        {
            _haveState = false;
            if (_xinputBroken) return;
            try
            {
                if (_connectedIndex >= 0)
                {
                    if (GetState((uint)_connectedIndex, out var s) == 0) { _state = s.Gamepad; _haveState = true; return; }
                    _connectedIndex = -1;
                    _rescanCooldown = 0;
                }
                if (_rescanCooldown-- > 0) return;
                _rescanCooldown = 120;
                for (uint i = 0; i < 4; i++)
                    if (GetState(i, out var s) == 0) { _connectedIndex = (int)i; _state = s.Gamepad; _haveState = true; return; }
            }
            catch (DllNotFoundException) { if (!_use910) _use910 = true; else _xinputBroken = true; }
            catch (EntryPointNotFoundException) { _xinputBroken = true; }
        }

        public static bool HasController => _haveState;

        private static bool TryXInput(out XINPUT_GAMEPAD pad)
        {
            pad = _state;
            return _haveState;
        }

        private static ushort GamePadButtons(out short rstickV)
        {
            rstickV = 0;
            nint p = Gfd.PadState;
            if (p == 0) return 0;
            ushort buttons = *(ushort*)p;
            int raw = (byte)*(ushort*)(p + 4) - 128;   // vertical: down = positive
            rstickV = (short)raw;
            return buttons;
        }

        public static bool IsPadButtonDown(ControllerToggleButton b)
        {
            if (b == ControllerToggleButton.None) return false;
            ushort xi = b switch { ControllerToggleButton.R3 => XI_RTHUMB, ControllerToggleButton.L3 => XI_LTHUMB, _ => XI_BACK };
            ushort gf = b switch { ControllerToggleButton.R3 => GFD_RTHUMB, ControllerToggleButton.L3 => GFD_LTHUMB, _ => GFD_BACK };
            if (TryXInput(out var pad) && (pad.wButtons & xi) != 0) return true;
            return (GamePadButtons(out _) & gf) != 0;
        }

        /// <summary>Right stick horizontal, -1..1, right = positive.</summary>
        public static float RightStickX()
        {
            if (!TryXInput(out var pad)) return 0f;
            float v = pad.sThumbRX / 32767f;
            const float dz = 0.24f;
            if (MathF.Abs(v) < dz) return 0;
            return MathF.Sign(v) * (MathF.Abs(v) - dz) / (1 - dz);
        }

        /// <summary>Right stick vertical, -1..1, up = positive.</summary>
        public static float RightStickY()
        {
            if (TryXInput(out var pad))
            {
                float v = pad.sThumbRY / 32767f;
                const float dz = 0.24f;
                if (MathF.Abs(v) < dz) return 0;
                return MathF.Sign(v) * (MathF.Abs(v) - dz) / (1 - dz);
            }
            GamePadButtons(out var rv);
            float g = -rv / 127f;
            return MathF.Abs(g) < 0.2f ? 0 : Math.Clamp(g, -1f, 1f);
        }

        /// <summary>Left stick (raw, before any game processing), -1..1, up = +. Includes WASD as fallback.</summary>
        public static Vector2 LeftStick()
        {
            Vector2 v = Vector2.Zero;
            if (TryXInput(out var pad))
            {
                v = new Vector2(pad.sThumbLX / 32767f, pad.sThumbLY / 32767f);
                const float dz = 0.24f;
                float len = v.Length();
                v = len < dz ? Vector2.Zero : v / len * Math.Min(1f, (len - dz) / (1 - dz));
            }
            if (v == Vector2.Zero && GameHasFocus())
            {
                if (IsKeyDown(0x57)) v.Y += 1; if (IsKeyDown(0x53)) v.Y -= 1;
                if (IsKeyDown(0x44)) v.X += 1; if (IsKeyDown(0x41)) v.X -= 1;
                if (v != Vector2.Zero) v = Vector2.Normalize(v);
            }
            return v;
        }

        public static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        public static bool GameHasFocus()
        {
            var h = GetForegroundWindow();
            if (h == 0) return false;
            GetWindowThreadProcessId(h, out var pid);
            return pid == _pid;
        }
    }
}
