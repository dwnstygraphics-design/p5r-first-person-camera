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
using Reloaded.Memory.SigScan.ReloadedII.Interfaces;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.20.9 diagnostic: which game code lowers a model's alpha (the proximity fade) while first person is on.
    ///
    /// Two assembly-only hooks (no managed code runs inside the game's call): at the entry of SetCharaColor
    /// (0x14119BCB0) and of the mesh colour setter body (0x144C59D60) they write (return address, object, colour, tag)
    /// into a 256-entry ring buffer in unmanaged memory. The field camera hook reads the buffer afterwards and logs every
    /// new caller that sets an alpha below 255 (once per caller and model name).
    /// </summary>
    public unsafe partial class Mod
    {
        private nint _ftBuf, _ftIdx;
        private long _ftRead;
        private readonly HashSet<string> _ftSeen = new();
        private readonly Dictionary<nint, string> _ftNames = new();
        private nint _ftBase;

        private void InstallFadeTrace(IStartupScanner scanner, nint baseAddr)
        {
            _ftBase = baseAddr;
            _ftBuf = Marshal.AllocHGlobal(256 * 32);
            _ftIdx = Marshal.AllocHGlobal(16);
            new Span<byte>((void*)_ftBuf, 256 * 32).Clear();
            *(long*)_ftIdx = 0;
            void Add(string sig, int tag, string what)
            {
                scanner.AddMainModuleScan(sig, res =>
                {
                    if (!res.Found) { Log($"Fade trace: {what} not found"); return; }
                    string[] asm =
                    {
                        "use64",
                        "push rax", "push rbx",
                        $"mov rax, 0x{_ftIdx:X}", "mov rbx, [rax]", "inc qword [rax]",
                        "and rbx, 255", "shl rbx, 5",
                        $"mov rax, 0x{_ftBuf:X}", "add rbx, rax",
                        "mov rax, [rsp+16]", "mov [rbx], rax",           // return address of the game's call
                        "mov [rbx+8], rcx", "mov [rbx+16], rdx",
                        $"mov qword [rbx+24], {tag}",
                        "pop rbx", "pop rax",
                    };
                    _hooks!.CreateAsmHook(asm, (long)(baseAddr + res.Offset), Reloaded.Hooks.Definitions.Enums.AsmHookBehaviour.ExecuteFirst).Activate();
                    Log($"Fade trace on {what} @ 0x{baseAddr + res.Offset:X}");
                });
            }
            Add("48 89 74 24 18 57 48 83 EC 20 48 8B F9 8B F2 48 8B 09 48 85 C9", 1, "SetCharaColor");
            Add("48 89 5C 24 18 48 89 74 24 20 57 48 83 EC 30 48 8B 59 40 48 89 6C 24 48", 2, "mesh colour setter");
        }

        /// <summary>Called from the field camera hook (game thread).</summary>
        private void ReadFadeTrace()
        {
            if (_ftBuf == 0 || _ftSeen.Count > 300) return;
            long idx = *(long*)_ftIdx;
            if (idx - _ftRead > 256) _ftRead = idx - 256;
            bool fpOn = s_noFadeAll;
            for (; _ftRead < idx; _ftRead++)
            {
                nint e = _ftBuf + (nint)((_ftRead & 255) * 32);
                nint ret = *(nint*)e, obj = *(nint*)(e + 8);
                uint color = (uint)*(long*)(e + 16);
                long tag = *(long*)(e + 24);
                if (!fpOn || (color & 0xFF) == 0xFF) continue;
                string name = tag == 2 ? MeshName(obj) : "chara 0x" + obj.ToString("X");
                string key = $"{tag}:{ret - _ftBase:X}:{name}";
                if (!_ftSeen.Add(key)) continue;
                Log($"[fadecall] {(tag == 1 ? "SetCharaColor" : "meshColor")} alpha={color & 0xFF} rgba=0x{color:X8} caller=P5R.exe+0x{(long)(ret - _ftBase):X} model={name}");
            }
        }

        private string MeshName(nint mesh)
        {
            if (_ftNames.TryGetValue(mesh, out var n)) return n;
            if (_ftNames.Count > 2048) _ftNames.Clear();
            string name = "";
            nint h = Gfd.Safe<nint>(mesh + MESH_HIERARCHY);
            if (h != 0)
                Gfd.WalkNodes(h, (nd, d) =>
                {
                    string nm = Gfd.NodeName(nd);
                    if (nm.Length > 5 && nm[0] == 'c' && char.IsDigit(nm[1]) && nm.Contains('_')) { name = nm; return Gfd.Walk.Stop; }
                    return Gfd.Walk.Continue;
                }, 400);
            if (name == "") name = "mesh 0x" + mesh.ToString("X");
            _ftNames[mesh] = name;
            return name;
        }
    }
}
