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

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.18.1 diagnostics: records access violations (0xC0000005) into fpcam_log.txt, so a crash shows WHERE it
    /// happened (faulting module + offset, the address it tried to read/write, registers, module return addresses on the
    /// stack). Registered as a vectored exception handler, so it also sees crashes in the mod's own JIT code, which .NET
    /// cannot catch. It never handles anything: every exception is passed on unchanged (EXCEPTION_CONTINUE_SEARCH).
    /// At most 8 records per session; Denuvo raises exceptions internally, those are not access violations.
    /// </summary>
    internal static unsafe class CrashLog
    {
        [DllImport("kernel32")] private static extern nint AddVectoredExceptionHandler(uint first, nint handler);
        [DllImport("kernel32")] private static extern bool GetModuleHandleExW(uint flags, nint addr, out nint module);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(nint module, char* buf, uint size);

        private static int s_records, s_busy;
        private static Action<string>? s_log;

        public static void Install(Action<string> log)
        {
            s_log = log;
            delegate* unmanaged<nint, int> h = &Handler;
            AddVectoredExceptionHandler(1, (nint)h);
        }

        private static string Where(nint addr)
        {
            if (addr == 0) return "0";
            if (!GetModuleHandleExW(0x4 | 0x2, addr, out nint mod) || mod == 0) return $"0x{addr:X} (no module: JIT/managed code or heap)";
            char* buf = stackalloc char[260];
            uint n = GetModuleFileNameW(mod, buf, 260);
            string name = Path.GetFileName(new string(buf, 0, (int)n));
            return $"{name}+0x{(long)(addr - mod):X}";
        }

        private static bool InModule(nint addr) => addr > 0x10000 && GetModuleHandleExW(0x4 | 0x2, addr, out nint mod) && mod != 0;

        [UnmanagedCallersOnly]
        private static int Handler(nint pointers)
        {
            const int CONTINUE_SEARCH = 0;
            try
            {
                nint rec = *(nint*)pointers, ctx = *(nint*)(pointers + 8);
                uint code = *(uint*)rec;
                if (code != 0xC0000005) return CONTINUE_SEARCH;
                nint at = *(nint*)(rec + 0x10);
                // v0.20.1: faults inside .NET code (JIT code, no module) are left to the runtime untouched. A null
                // reference in managed code also starts as an access violation, even when a try/catch handles it, and
                // running heavy managed code (stack traces, module lists) in this handler at that moment can itself
                // destabilise the runtime. Only faults in native modules (game, Windows, drivers, overlays) are logged.
                if (!InModule(at)) return CONTINUE_SEARCH;
                if (s_records >= 8 || Interlocked.Exchange(ref s_busy, 1) != 0) return CONTINUE_SEARCH;
                s_records++;
                long kind = *(long*)(rec + 0x20);
                nint target = *(nint*)(rec + 0x28);
                nint rsp = *(nint*)(ctx + 0x98);
                var sb = new StringBuilder();
                sb.Append($"ACCESS VIOLATION #{s_records} (thread {Environment.CurrentManagedThreadId}) at {Where(at)}: ");
                sb.Append(kind switch { 0 => "read", 1 => "write", 8 => "execute", _ => $"op{kind}" }).Append($" of 0x{target:X}\n");
                sb.Append($"      rax=0x{*(long*)(ctx + 0x78):X} rcx=0x{*(long*)(ctx + 0x80):X} rdx=0x{*(long*)(ctx + 0x88):X} rbx=0x{*(long*)(ctx + 0x90):X} rsp=0x{rsp:X} r8=0x{*(long*)(ctx + 0xB8):X}\n      stack:");
                int shown = 0;
                if (Gfd.Readable(rsp, 8 * 64))
                    for (int i = 0; i < 64 && shown < 12; i++)
                    {
                        nint v = *(nint*)(rsp + i * 8);
                        if (InModule(v)) { sb.Append(' ').Append(Where(v)); shown++; }
                    }
                // which .NET code (and so which mod) this thread was running when it crashed
                var th = Thread.CurrentThread;
                sb.Append($"\n      thread: name='{th.Name}' pool={th.IsThreadPoolThread} background={th.IsBackground}");
                try
                {
                    var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
                    int k = 0;
                    foreach (var f in frames)
                    {
                        var m = f.GetMethod();
                        if (m == null) continue;
                        sb.Append($"\n      at {m.DeclaringType?.Assembly.GetName().Name}: {m.DeclaringType?.FullName}.{m.Name}");
                        if (++k >= 25) break;
                    }
                    if (k == 0) sb.Append("\n      (no managed frames: native code only)");
                }
                catch (Exception e) { sb.Append("\n      (managed stack unavailable: " + e.GetType().Name + ")"); }
                // first record only: every non-Windows DLL in the process (injected overlays such as RivaTuner/RTSS,
                // Afterburner, Discord, Steam overlay show up here)
                if (s_records == 1)
                {
                    try
                    {
                        var names = new List<string>();
                        foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                        {
                            string path = m.FileName ?? "";
                            if (path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) continue;
                            names.Add(Path.GetFileName(path));
                        }
                        sb.Append("\n      non-Windows modules in the game: " + string.Join(", ", names));
                    }
                    catch (Exception e) { sb.Append("\n      (module list unavailable: " + e.GetType().Name + ")"); }
                }
                s_log?.Invoke(sb.ToString());
                Interlocked.Exchange(ref s_busy, 0);
            }
            catch { Interlocked.Exchange(ref s_busy, 0); }
            return CONTINUE_SEARCH;
        }
    }
}
