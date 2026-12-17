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

using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.20.33: the game's immediate 2D primitive functions (0x1401D7FC0 .. 0x1401D88C0, one per vertex format;
    /// screen position x,y,z is always the first 12 bytes of a vertex). Every 2D draw callback ends up here.
    /// In first person the primitives emitted by a hidden UI element are dropped - the element's callback itself still
    /// runs, so dialogue logic, bust-up animation and input are untouched. Third person never filters anything.
    /// </summary>
    public unsafe partial class Mod
    {
        [ThreadStatic] private static nint t_curCb;
        [ThreadStatic] private static int t_curLayer;
        [ThreadStatic] private static int t_curChara;
        [ThreadStatic] private static nint t_scanFrom;     // stack address in the hook's entry frame: the caller scan starts above our own frames      // character of the bust-up slot being processed (0 = none)
        private static long s_speakerTicks;
        private static volatile nint[] s_primHidden = Array.Empty<nint>();

        [Function(CallingConventions.Microsoft)]
        public delegate void Prim5Fn(int ctx, int prim, nint verts, int count, int flags);
        [Function(CallingConventions.Microsoft)]
        public delegate void Prim8Fn(int ctx, int prim, nint verts, int nverts, nint idx, int nidx, int idx16, int flags);
        [Function(CallingConventions.Microsoft)]
        public delegate void BustupSlotFn(nint slot);

        private IHook<Prim5Fn>? _primA, _primB, _primC;      // non-indexed: stride 24 / 16 / 24
        private IHook<Prim8Fn>? _primD, _primE, _primF;      // indexed:     stride 24 / 36 / 16
        private IHook<BustupSlotFn>? _bustupSlotHook;

        // prologue bytes checked before hooking, so another game version is never patched blindly
        private void InitPrim2D(nint baseAddr)
        {
            bool Check(long rva, string hex)
            {
                byte* p = (byte*)(baseAddr + (nint)rva);
                var b = Convert.FromHexString(hex.Replace(" ", ""));
                for (int i = 0; i < b.Length; i++) if (p[i] != b[i]) { Log($"[prim] 0x{rva:X}: unexpected bytes - not hooked"); return false; }
                return true;
            }
            try
            {
                if (Check(0x1D8460, "48895C2408 48896C2410 4889742418")) _primA = _hooks!.CreateHook<Prim5Fn>(PrimA, baseAddr + 0x1D8460).Activate();
                if (Check(0x1D8690, "48895C2408 48896C2410 4889742418")) _primB = _hooks!.CreateHook<Prim5Fn>(PrimB, baseAddr + 0x1D8690).Activate();
                if (Check(0x1D88C0, "48895C2408 48896C2410 48897C2418")) _primC = _hooks!.CreateHook<Prim5Fn>(PrimC, baseAddr + 0x1D88C0).Activate();
                if (Check(0x1D7FC0, "48895C2408 44894C2420 88542410")) _primD = _hooks!.CreateHook<Prim8Fn>(PrimD, baseAddr + 0x1D7FC0).Activate();
                if (Check(0x1D8170, "488BC4 48895820 885010")) _primE = _hooks!.CreateHook<Prim8Fn>(PrimE, baseAddr + 0x1D8170).Activate();
                if (Check(0x1D82E0, "48895C2408 48896C2418 44894C2420")) _primF = _hooks!.CreateHook<Prim8Fn>(PrimF, baseAddr + 0x1D82E0).Activate();
                if (Check(0x1625030, "48895C2420 55 56 57 4154 4156")) _bustupSlotHook = _hooks!.CreateHook<BustupSlotFn>(BustupSlot, baseAddr + 0x1625030).Activate();
                Log($"[prim] 2D primitive hooks: {(_primA != null ? 1 : 0) + (_primB != null ? 1 : 0) + (_primC != null ? 1 : 0) + (_primD != null ? 1 : 0) + (_primE != null ? 1 : 0) + (_primF != null ? 1 : 0)}/6, bust-up slot hook {(_bustupSlotHook != null ? "on" : "off")}");
            }
            catch (Exception e) { Log("[prim] hook error: " + e.Message); }
        }

        private void BustupSlot(nint slot)
        {
            int prev = t_curChara;
            t_curChara = *(short*)(slot + 6);
            // v0.20.34: the shown bust-up (state 4) names the speaker for the speech bubble
            if (*(ushort*)slot == 4 && t_curChara > 1) { s_speakerChara = t_curChara; s_speakerTicks = Environment.TickCount64; }
            try { _bustupSlotHook!.OriginalFunction(slot); }
            finally { t_curChara = prev; }
        }

        // v0.20.35: every primitive goes through PrimPlan: draw A (original / faded copy) and optionally B (bubble copy)
        private void PrimA(int c, int p, nint v, int n, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(0, 24, v, n, out var a, out var b); if (a != 0) _primA!.OriginalFunction(c, p, a, n, f); if (b != 0) _primA!.OriginalFunction(c, p, b, n, f); }
        private void PrimB(int c, int p, nint v, int n, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(1, 16, v, n, out var a, out var b); if (a != 0) _primB!.OriginalFunction(c, p, a, n, f); if (b != 0) _primB!.OriginalFunction(c, p, b, n, f); }
        private void PrimC(int c, int p, nint v, int n, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(2, 24, v, n, out var a, out var b); if (a != 0) _primC!.OriginalFunction(c, p, a, n, f); if (b != 0) _primC!.OriginalFunction(c, p, b, n, f); }
        private void PrimD(int c, int p, nint v, int n, nint i, int ni, int i16, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(3, 24, v, n, out var a, out var b); if (a != 0) _primD!.OriginalFunction(c, p, a, n, i, ni, i16, f); if (b != 0) _primD!.OriginalFunction(c, p, b, n, i, ni, i16, f); }
        private void PrimE(int c, int p, nint v, int n, nint i, int ni, int i16, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(4, 36, v, n, out var a, out var b); if (a != 0) _primE!.OriginalFunction(c, p, a, n, i, ni, i16, f); if (b != 0) _primE!.OriginalFunction(c, p, b, n, i, ni, i16, f); }
        private void PrimF(int c, int p, nint v, int n, nint i, int ni, int i16, int f) { nint mark = 0; t_scanFrom = (nint)(&mark); PrimPlan(5, 16, v, n, out var a, out var b); if (a != 0) _primF!.OriginalFunction(c, p, a, n, i, ni, i16, f); if (b != 0) _primF!.OriginalFunction(c, p, b, n, i, ni, i16, f); }

        // ---- diagnostics: which UI element draws what, where on screen ----
        private sealed class PrimAcc { public int Calls, Hidden; public long Verts; public float X0 = float.MaxValue, Y0 = float.MaxValue, X1 = float.MinValue, Y1 = float.MinValue; }
        private readonly Dictionary<(nint cb, int layer, int fn, int chara), PrimAcc> _primStats = new();
        private readonly object _primLock = new();
        private long _primLogTicks;

        private void PrimStat(int fn, int stride, nint v, int n, bool hidden)
        {
            if (!s_fpUi || !_configuration.DebugLog) return;
            try
            {
                // v0.20.38: primitives drawn outside the 2D layers (battle UI) are grouped by the game function that drew them
                nint who = t_curCb;
                int layer = t_curCb == 0 ? -1 : t_curLayer;
                if (who == 0) { who = PrimCaller(); layer = -2; }
                var key = (who, layer, fn, t_curChara);
                lock (_primLock)
                {
                    if (!_primStats.TryGetValue(key, out var a)) _primStats[key] = a = new PrimAcc();
                    a.Calls++; if (hidden) a.Hidden++;
                    a.Verts += n;
                    if (v != 0 && n > 0 && n < 8192)
                        for (int i = 0; i < n; i++)
                        {
                            float* q = (float*)(v + i * stride);
                            float x = q[0], y = q[1];
                            if (float.IsFinite(x) && float.IsFinite(y))
                            { if (x < a.X0) a.X0 = x; if (y < a.Y0) a.Y0 = y; if (x > a.X1) a.X1 = x; if (y > a.Y1) a.Y1 = y; }
                        }
                }
            }
            catch { }
        }

        private static nint s_exeEnd;
        /// <summary>
        /// v0.20.39: the caller of the primitive, found by scanning the stack for the first return address into P5R.exe
        /// (a value right after a CALL instruction) outside the 2D primitive helpers. The OS stack walk (v0.20.38) stopped
        /// at the hook stub and found nothing.
        /// </summary>
        private nint PrimCaller()
        {
            try
            {
                if (s_exeEnd == 0) s_exeEnd = _gameBase + System.Diagnostics.Process.GetCurrentProcess().MainModule!.ModuleMemorySize;
                // v0.20.41: start in the hook entry frame - scanning from here (v0.20.40) also hit our own locals
                // (the probe's address itself), which made every primitive look like the probed one
                nint* sp = (nint*)t_scanFrom;
                if (sp == null) return 0;
                for (int i = 1; i < 1024; i++)
                {
                    nint a = sp[i];
                    if (a < _gameBase + 0x1000 || a >= s_exeEnd - 8) continue;
                    long rva = a - _gameBase;
                    if ((rva >= 0x1B1000 && rva < 0x1B1500) || (rva >= 0x1D7F00 && rva < 0x1D8A60)) continue;
                    byte* c = (byte*)a;
                    bool afterCall = c[-5] == 0xE8 || (c[-6] == 0xFF && c[-5] == 0x15) || (c[-2] == 0xFF && (c[-1] & 0xF8) == 0xD0) || (c[-3] == 0xFF && (c[-2] & 0x38) == 0x10);
                    if (afterCall) return a;
                }
            }
            catch { }
            return 0;
        }

        // ---- v0.20.40 battle UI probe: F8 / F7 step through the battle UI draw functions, hiding one at a time ----
        // v0.20.42: the first 20 are identified (labels, circle, banner, hints); now the remaining full-screen / large
        // draws, to find the red-black effect around the body
        private static readonly long[] BattleProbeList =
        {
            0x11C69ED, 0x11C6B29, 0x11C6B5B, 0x1F6091, 0x1F612F, 0x1F5F72, 0x1900BD, 0xAB3423, 0x1E7916, 0xAFB171,
            0x1F5CCA, 0x1F5BC2, 0x13B26A7, 0x13B1B2E, 0x426B53, 0x13B1D4A
        };
        private static int s_probeTotal, s_probeHits;
        private static volatile int s_battleProbeIdx = -1;   // -1 = nothing hidden
        private static nint s_battleProbeCaller;
        private bool _f8Was, _f7Was;
        private void PollBattleProbe()
        {
            if (!_configuration.BattleUiProbe) { s_battleProbeIdx = -1; s_battleProbeCaller = 0; return; }
            // v0.20.42 self-check: one draw function cannot be most of the battle UI - if it is, the caller lookup is
            // broken (v0.20.40) and the probe switches itself off instead of hiding everything
            if (s_battleProbeCaller != 0 && s_probeTotal > 2000)
            {
                if (s_probeHits > s_probeTotal * 0.6) { Log($"[battle probe] WARNING: {s_probeHits} of {s_probeTotal} primitives matched one caller - caller lookup broken, probe stopped"); s_battleProbeIdx = -1; s_battleProbeCaller = 0; }
                s_probeTotal = s_probeHits = 0;
            }
            bool f8 = Input.IsKeyDown(0x77), f7 = Input.IsKeyDown(0x76);
            int step = (f8 && !_f8Was ? 1 : 0) - (f7 && !_f7Was ? 1 : 0);
            _f8Was = f8; _f7Was = f7;
            if (step == 0) return;
            int i = s_battleProbeIdx + step;
            if (i >= BattleProbeList.Length) i = -1;
            if (i < -1) i = BattleProbeList.Length - 1;
            s_battleProbeIdx = i;
            s_battleProbeCaller = i < 0 ? 0 : _gameBase + (nint)BattleProbeList[i];
            Log(i < 0 ? "[battle probe] #0: nothing hidden" : $"[battle probe] #{i + 1}: hiding caller 0x{BattleProbeList[i]:X}");
        }

        private void PrimDiag()
        {
            long now = Environment.TickCount64;
            if (now - _primLogTicks < 2000) return;
            _primLogTicks = now;
            string[] fnName = { "A24", "B16", "C24", "D24i", "E36i", "F16i" };
            lock (_primLock)
            {
                if (_primStats.Count == 0) return;
                var sb = new System.Text.StringBuilder("[prim] 2 s of first-person 2D (cb, layer, fn, chara: calls/hidden, verts, screen box):");
                foreach (var kv in _primStats.OrderBy(k => k.Key.layer).ThenBy(k => k.Key.cb))
                {
                    var (cb, layer, fn, chara) = kv.Key; var a = kv.Value;
                    string who = cb == 0 ? "outside-2D-layers" : layer == -2 ? $"caller 0x{cb - _gameBase:X}" : $"0x{cb - _gameBase:X}";
                    sb.Append($"\n   {who} L{layer} {fnName[fn]} ch{chara}: {a.Calls}/{a.Hidden}, {a.Verts} v, ({a.X0:F0},{a.Y0:F0})-({a.X1:F0},{a.Y1:F0})");
                }
                Log(sb.ToString());
                _primStats.Clear();
            }
        }
    }
}
