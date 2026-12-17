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

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.20.26 diagnostic (read-only): P5R_ARFix 2.4.5 logged "Hook failed at 1401A1981 / 1401A1A2C" (its two
    /// aspect "Fit" hooks) and the game rendered 16:9 (P5RE's DLSS target 2560x1440). This logs the bytes at those
    /// two places 5 s and 30 s after start and, if something put a jump there, which module it jumps into - i.e. who
    /// hooked them first. Nothing is written.
    /// </summary>
    public unsafe partial class Mod
    {
        private void StartArFixProbe(nint baseAddr)
        {
            var t = new Thread(() =>
            {
                try
                {
                    foreach (int wait in new[] { 5000, 25000 })
                    {
                        Thread.Sleep(wait);
                        foreach (long rva in new long[] { 0x1A197F, 0x1A1A2A })
                        {
                            nint p = baseAddr + (nint)rva;
                            if (!Gfd.Readable(p, 16)) continue;
                            var sb = new System.Text.StringBuilder();
                            for (int i = 0; i < 16; i++) sb.Append($"{*(byte*)(p + i):X2} ");
                            string who = "";
                            for (int i = 0; i < 4; i++)
                            {
                                byte b = *(byte*)(p + i);
                                if (b == 0xE9) { nint dst = p + i + 5 + *(int*)(p + i + 1); who = $" -> jmp to 0x{dst:X} ({ModuleOf(dst)})"; break; }
                                if (b == 0xFF && *(byte*)(p + i + 1) == 0x25) { nint dst = *(nint*)(p + i + 6 + *(int*)(p + i + 2)); who = $" -> jmp to 0x{dst:X} ({ModuleOf(dst)})"; break; }
                            }
                            Log($"[arfix probe] +{(wait == 5000 ? 5 : 30)}s P5R.exe+0x{rva:X}: {sb}{who}");
                        }
                    }
                }
                catch (Exception e) { Log("[arfix probe] " + e.Message); }
            }) { IsBackground = true };
            t.Start();
        }

        private static string ModuleOf(nint addr)
        {
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                if (addr >= m.BaseAddress && addr < m.BaseAddress + m.ModuleMemorySize) return m.ModuleName;
            return "no module (hook trampoline memory)";
        }
    }
}
