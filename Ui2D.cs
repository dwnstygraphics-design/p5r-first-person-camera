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

using System.Runtime.InteropServices;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.20.26: first-person UI, at the level where P5R really draws its 2D.
    ///
    /// v0.20.25 tried task render functions; the log showed almost every UI task has render function 0 - the UI tasks
    /// (bustup, CalcMsgMng, itfMsgProcWinBack, ...) only QUEUE 2D draw commands. Those commands are executed by the
    /// 'drawTask' render function (0x1416272C0), which runs the 0x61 draw layers through 0x1416273B0:
    ///   for each layer (0x38-byte list head at 0x142950FF0): for each node { cb1(node, arg1); cb2(node, arg2) }
    /// (node: next +0x00, cb1 +0x10, cb2 +0x18, arg1 +0x20, arg2 +0x28, flags +0x30).
    /// This hook re-implements that loop 1:1 and, only while first person is on screen, skips the nodes whose
    /// callback is listed in "UI hidden in first person". Third person always runs the game's original function.
    /// The debug log lists which callbacks appear / disappear on which layer ("[ui2d]") to identify each element.
    /// </summary>
    public unsafe partial class Mod
    {
        [Function(CallingConventions.Microsoft)]
        public delegate void Draw2DLayersFn(uint first, uint end);

        private IHook<Draw2DLayersFn>? _draw2dHook;
        private nint _layerBase;
        internal static volatile bool s_fpUi;
        private static volatile nint[] s_ui2dHidden = Array.Empty<nint>();
        private string _ui2dCfg = "\u0000";

        // diagnostics (render thread)
        private readonly HashSet<(uint, nint, nint)> _ui2dFrame = new(), _ui2dLast = new();
        private long _ui2dLogTicks;
        private bool _ui2dLoggedInit;

        private void InitUi2D(Reloaded.Memory.SigScan.ReloadedII.Interfaces.IStartupScanner scanner, nint baseAddr)
        {
            scanner.AddMainModuleScan("48 83 EC 28 3B CA 0F 83 ?? ?? ?? ?? 48 89 5C 24 30 48 89 74 24 38 8B C1 48 89 7C 24 20 48 6B F8 38", res =>
            {
                if (!res.Found) { Log("[ui2d] 2D layer executor not found - first-person UI disabled"); return; }
                nint fn = baseAddr + res.Offset;
                _layerBase = fn + 0x21 + 7 + *(int*)(fn + 0x24);
                _draw2dHook = _hooks!.CreateHook<Draw2DLayersFn>(Draw2DLayers, fn).Activate();
                Log($"[ui2d] 2D layer executor hooked at 0x{fn:X} (layers 0x{_layerBase:X})");
            });
        }

        private void RefreshUi2DConfig()
        {
            // v0.20.27: named elements, identified from the v0.20.26 log (Leblanc, talking to Sojiro): opening the dialogue
            // adds exactly these 2D callbacks (layer 75 first, layers 77/78 0.4 s later, all removed when it closes).
            // 0x1693010 / 0x16920D0 sit in the message-window code (MsgWindowWork2, 0x14166xxxx-0x14169xxxx);
            // 0x16BCE10 / 0x16BCC80 sit next to the bust-up code (task 'bustup' is created at 0x1416BF0A6).
            // 0x1625910 (layer 73, 'bustup') draws the portrait, but it also runs the bust-up state machine
            // (0x141625030); skipping it froze conversations in first person (v0.20.31, user-verified) -> not skipped.
            // v0.20.33: the callbacks are no longer skipped - they all run (dialogue logic, animation and input stay
            // intact); only the 2D primitives they emit are dropped (see Prim2D.cs). The portrait callback 0x1625910
            // keeps Joker's own bust-up (answer choices).
            // v0.20.34: with the speech bubble on, the dialogue window is moved instead of hidden (Bubble.cs)
            string c = (_configuration.HideDialogueBox && !_configuration.SpeechBubble ? "0x1693010,0x16920D0,0x16BCE10,0x16BCC80," : "")
                     + (_configuration.HiddenUi2D ?? "");
            if (c == _ui2dCfg) return;
            _ui2dCfg = c;
            var list = new List<nint>();
            foreach (var part in c.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string p = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? part[2..] : part;
                if (long.TryParse(p, System.Globalization.NumberStyles.HexNumber, null, out long rva) && rva > 0)
                    list.Add(_gameBase + (nint)rva);
            }
            s_ui2dHidden = list.ToArray();
            Log($"[ui2d] hidden in first person: {(list.Count == 0 ? "(none)" : c)}");
        }

        private void Draw2DLayers(uint first, uint end)
        {
            bool fp = s_fpUi && _configuration.FirstPersonUi;
            bool diag = fp && _configuration.DebugLog;
            if (!fp || _layerBase == 0)
            {
                _draw2dHook!.OriginalFunction(first, end);
                return;
            }
            s_primHidden = s_ui2dHidden;
            // 1:1 copy of 0x1416273B0; every callback runs, the current one is remembered for the primitive hooks
            for (uint layer = first; layer < end; layer++)
            {
                nint node = _layerBase + (nint)layer * 0x38;
                for (int guard = 0; node != 0 && guard < 100000; guard++)
                {
                    // exactly the original order: cb1 is read, gated and called, then cb2 is read again (cb1 may change it)
                    nint cb1 = *(nint*)(node + 0x10);
                    if (cb1 != 0)
                    {
                        if (diag) _ui2dFrame.Add((layer, cb1, 0));
                        bool gate = (*(byte*)(node + 0x30) & 1) != 0 && *(nint*)node == 0;
                        if (!gate)
                        {
                            t_curCb = cb1; t_curLayer = (int)layer;
                            if (cb1 == _gameBase + 0x1693010) Volatile.Write(ref s_dialogTicks, Environment.TickCount64);
                            ((delegate* unmanaged<nint, nint, void>)cb1)(node, *(nint*)(node + 0x20));
                            t_curCb = 0;
                        }
                    }
                    nint cb2 = *(nint*)(node + 0x18);
                    if (cb2 != 0)
                    {
                        if (diag) _ui2dFrame.Add((layer, 0, cb2));
                        bool gate = (*(byte*)(node + 0x30) & 1) != 0 && *(nint*)node == 0;
                        if (!gate)
                        {
                            t_curCb = cb2; t_curLayer = (int)layer;
                            ((delegate* unmanaged<nint, nint, void>)cb2)(node, *(nint*)(node + 0x28));
                            t_curCb = 0;
                        }
                    }
                    node = *(nint*)node;
                }
            }
            if (end >= 0x61) { BubbleFrameEnd(); BattleFrameEnd(); if (diag) { Ui2DDiag(); PrimDiag(); } }     // the last layer range of the frame
        }

        private void Ui2DDiag()
        {
            long now = Environment.TickCount64;
            if (now - _ui2dLogTicks < 400) { _ui2dFrame.Clear(); return; }
            _ui2dLogTicks = now;
            string R(nint p) => p == 0 ? "0" : $"0x{p - _gameBase:X}";
            if (!_ui2dLoggedInit)
            {
                _ui2dLoggedInit = true;
                Log("[ui2d] first-person frame, 2D callbacks: " + string.Join(", ", _ui2dFrame.OrderBy(x => x.Item1).Select(x => $"L{x.Item1}:{R(x.Item2)}/{R(x.Item3)}")));
            }
            else
            {
                foreach (var x in _ui2dFrame) if (!_ui2dLast.Contains(x)) Log($"[ui2d] + layer {x.Item1}: {R(x.Item2)} / {R(x.Item3)}");
                foreach (var x in _ui2dLast) if (!_ui2dFrame.Contains(x)) Log($"[ui2d] - layer {x.Item1}: {R(x.Item2)} / {R(x.Item3)}");
            }
            _ui2dLast.Clear();
            foreach (var x in _ui2dFrame) _ui2dLast.Add(x);
            _ui2dFrame.Clear();
        }
    }
}
