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
using p5rpc.firstpersoncamera.Configuration;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.20.42: first-person battle UI.
    /// The battle UI is drawn outside the 2D layers; its pieces were identified with the battle UI probe (v0.20.41 log):
    ///   command labels (ORDER / PERSONA / GUN / ITEM / GUARD / ATTACK)  caller 0x13B1412
    ///   target circle / heart / marks around the target                    callers in TargetCallers
    /// The game places all of them with ITS battle camera. In first person:
    ///  - the selected target is found where the circle points (ray from the game camera through the circle's centre,
    ///    nearest skeleton along that ray), the first-person view turns to it when the target changes (like vanilla)
    ///  - the circle pieces are moved by (first-person projection - game projection) of that target
    ///  - the command labels are hidden, moved next to the target circle, or left as they are (option)
    /// </summary>
    public unsafe partial class Mod
    {
        private const long LabelsCaller = 0x13B1412, IconsCaller = 0x13B863B;   // ring texts / ring button icons
        private static readonly long[] TargetCallers =
        {
            0xAEF073, 0xAEFD0A, 0xAEFD26, 0xAEFD42, 0x2A758, 0x1920A6, 0x1920DD, 0x1B81FF, 0x29EE7A,
            0x1900BD, 0x1F5F72, 0x587861, 0x1CDF24, 0x19CEF8, 0x18D961, 0x44E646, 0x982AA7
        };
        private static nint[] s_targetCallers = Array.Empty<nint>();
        private static nint s_labelsCaller, s_iconsCaller;

        // render thread -> game thread: where the game drew the circle this frame (UI space 1920x1080)
        private static float s_retX0, s_retY0, s_retX1, s_retY1; private static long s_retTicks;
        private static float s_rfX0 = float.MaxValue, s_rfY0 = float.MaxValue, s_rfX1 = float.MinValue, s_rfY1 = float.MinValue;
        // game thread -> render thread: how to move the pieces
        private static volatile bool s_battleUiOn;
        private static float s_tgtDX, s_tgtDY;                  // circle shift
        private static float s_lblFromX, s_lblFromY, s_lblToX, s_lblToY, s_lblScale = 1f;
        private static volatile bool s_haveTarget;

        private Matrix4x4 _battleGameView; private bool _haveBattleGameView;
        private Vector3 _tgtPos; private bool _haveTgt; private float _lastRetCX = -1, _lastRetCY = -1;
        private bool _snapping; private long _tgtLogTicks, _tgtSearchTicks;

        private void InitBattleUi()
        {
            s_targetCallers = TargetCallers.Select(r => _gameBase + (nint)r).ToArray();
            s_labelsCaller = _gameBase + (nint)LabelsCaller;
            s_iconsCaller = _gameBase + (nint)IconsCaller;
        }

        /// <summary>Game thread (SceneLook, battle, after look input): turn to the target when it changes.</summary>
        private void BattleAim(in Matrix4x4 gameView, nint scene, float dt)
        {
            _battleGameView = gameView; _haveBattleGameView = true;
            var cfg = _configuration;
            long now = Environment.TickCount64;
            if (now - Volatile.Read(ref s_retTicks) > 300) { _haveTgt = false; s_haveTarget = false; return; }
            float cx = (s_retX0 + s_retX1) * 0.5f, cy = (s_retY0 + s_retY1) * 0.5f;
            bool moved = _lastRetCX < 0 || MathF.Abs(cx - _lastRetCX) > 60f || MathF.Abs(cy - _lastRetCY) > 60f
                         || now - _tgtSearchTicks > 1500;   // v0.20.43: re-checked regularly, never stuck on a wrong target
            if ((moved || !_haveTgt) && now - _tgtSearchTicks > 250)
            {
                _tgtSearchTicks = now;
                _lastRetCX = cx; _lastRetCY = cy;
                if (FindTargetAt(cx, cy, gameView, scene, out var p))
                {
                    bool newTarget = !_haveTgt || Vector3.Distance(p, _tgtPos) > 40f;
                    _tgtPos = p; _haveTgt = true; s_haveTarget = true;
                    if (newTarget && cfg.BattleSnapToTarget) _snapping = true;
                }
            }
            if (_snapping && _haveTgt && _lookHead != 0)
            {
                Vector3 eye = Gfd.NodeWorldPos(_lookHead);
                Vector3 d = _tgtPos - eye;
                Vector3 flat = new(d.X, 0, d.Z);
                if (flat.LengthSquared() > 1f)
                {
                    flat = Vector3.Normalize(flat);
                    float wantPitch = MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z));
                    float k = 1f - MathF.Exp(-dt / Math.Max(0.02f, cfg.BattleSnapTime / 3f));
                    _fwd = Vector3.Normalize(Vector3.Lerp(_fwd, flat, k));
                    _pitch += (wantPitch - _pitch) * k;
                    if (Vector3.Dot(_fwd, flat) > 0.9995f && MathF.Abs(wantPitch - _pitch) < 0.01f) _snapping = false;
                }
                else _snapping = false;
            }
        }

        /// <summary>
        /// v0.20.43: ray from the game camera through UI point (x,y). Shadows have no "Bip01" skeleton (v0.20.42 only
        /// found party members, at last Morgana), so every scene node along the ray counts, except the party: nodes of
        /// models with a party / human id (cDDDD) are skipped. Without a node near the ray, the ray's crossing with a
        /// plane at enemy-centre height is used.
        /// </summary>
        private bool FindTargetAt(float x, float y, in Matrix4x4 gameView, nint scene, out Vector3 pos)
        {
            pos = default;
            nint cam = Gfd.Readable(scene + Gfd.SCENE_CAMERA, 8) ? *(nint*)(scene + Gfd.SCENE_CAMERA) : 0;
            float fovy = cam != 0 ? Gfd.Safe<float>(cam + Gfd.CAMERA_FOVY) : 45f;
            if (fovy <= 1f || fovy >= 170f || !Matrix4x4.Invert(gameView, out var w)) return false;
            float th = MathF.Tan(fovy * MathF.PI / 360f);
            float nx = x / 1920f * 2f - 1f, ny = 1f - y / 1080f * 2f;
            Vector3 dirV = Vector3.Normalize(new Vector3(nx * th * _aspect, ny * th, -1f));
            Vector3 o = w.Translation;
            Vector3 dir = Vector3.Normalize(Vector3.TransformNormal(dirV, w));

            // party heads (and Joker): their whole bodies are excluded
            var party = new List<Vector3>();
            for (int slot = 0; slot < 2; slot++)
            {
                nint h = Hierarchy(slot);
                if (h == 0 || !Gfd.Readable(h, 0x120)) continue;
                foreach (var (head, model, _) in SceneHeads(h))
                    if (model.Length == 0 || model.StartsWith("c", StringComparison.OrdinalIgnoreCase)) party.Add(Gfd.NodeWorldPos(head));
            }
            if (_lookHead != 0) party.Add(Gfd.NodeWorldPos(_lookHead));
            bool NearParty(Vector3 p)
            {
                foreach (var q in party)
                {
                    float dx = p.X - q.X, dz = p.Z - q.Z;
                    if (dx * dx + dz * dz < 70f * 70f && p.Y < q.Y + 40f) return true;   // under / around a party head
                }
                return false;
            }

            float best = float.MaxValue; nint bestNode = 0; Vector3 bestPos = default; int count = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                nint h = Hierarchy(slot);
                if (h == 0 || !Gfd.Readable(h, 0x120)) continue;
                Gfd.WalkNodes(h, (n, d) =>
                {
                    if (d < 2) return Gfd.Walk.Continue;
                    Vector3 p = Gfd.NodeWorldPos(n);
                    if (!Gfd.IsFinite(p) || p == Vector3.Zero) return Gfd.Walk.Continue;
                    Vector3 rel = p - o;
                    float t = Vector3.Dot(rel, dir);
                    if (t < 80f || t > 5000f) return Gfd.Walk.Continue;
                    float off = (rel - dir * t).Length() / t;
                    if (off > 0.12f || NearParty(p)) return Gfd.Walk.Continue;
                    count++;
                    if (off < best) { best = off; bestNode = n; bestPos = p; }
                    return Gfd.Walk.Continue;
                }, 120000);
            }
            string how;
            if (bestNode != 0) { pos = bestPos; how = $"node '{Gfd.NodeName(bestNode)}' offset {best:F3} ({count} near the ray)"; }
            else
            {
                // fallback: the ray at enemy-centre height (Joker's feet + BattleTargetHeight)
                float floorY = _lookHead != 0 ? Gfd.NodeWorldPos(_lookHead).Y - 150f : 0f;
                float py = floorY + _configuration.BattleTargetHeight;
                if (MathF.Abs(dir.Y) < 1e-3f) return false;
                float t = (py - o.Y) / dir.Y;
                if (t < 80f || t > 5000f) return false;
                pos = o + dir * t; how = "plane fallback";
            }
            if (_configuration.DebugLog && Environment.TickCount64 - _tgtLogTicks > 500)
            {
                _tgtLogTicks = Environment.TickCount64;
                Log($"[battle ui] target at UI ({x:F0},{y:F0}): {how}, pos {pos}, party excluded {party.Count}");
            }
            return true;
        }

        /// <summary>Game thread, final view known: shifts for the render thread.</summary>
        private void UpdateBattleUi(nint scene, in Matrix4x4 fpView)
        {
            var cfg = _configuration;
            bool on = s_fpUi && cfg.FirstPersonUi && _state == CamState.Battle && _haveBattleGameView;
            s_battleUiOn = on;
            if (!on) { s_tgtDX = s_tgtDY = 0; return; }
            nint cam = Gfd.Readable(scene + Gfd.SCENE_CAMERA, 8) ? *(nint*)(scene + Gfd.SCENE_CAMERA) : 0;
            float fovy = cam != 0 ? Gfd.Safe<float>(cam + Gfd.CAMERA_FOVY) : 45f;
            if (fovy <= 1f || fovy >= 170f) return;
            float th = MathF.Tan(fovy * MathF.PI / 360f);
            bool Proj(in Matrix4x4 v, Vector3 p, out float sx, out float sy)
            {
                Vector3 q = Vector3.Transform(p, v);
                sx = sy = 0;
                if (q.Z > -1f) return false;
                sx = (q.X / -q.Z / (th * _aspect) * 0.5f + 0.5f) * 1920f;
                sy = (0.5f - q.Y / -q.Z / th * 0.5f) * 1080f;
                return true;
            }
            // circle: game projection -> first-person projection of the same target
            if (_haveTgt && Proj(_battleGameView, _tgtPos, out float gx, out float gy) && Proj(fpView, _tgtPos, out float fx, out float fy))
            { s_tgtDX = fx - gx; s_tgtDY = fy - gy; }
            else { s_tgtDX = s_tgtDY = 0; }
            // labels: they surround Joker in the game's view; move that centre next to the target circle
            if (_lookHead != 0 && Proj(_battleGameView, Gfd.NodeWorldPos(_lookHead) - new Vector3(0, 40f, 0), out float jx, out float jy))
            {
                float rcx = (s_retX0 + s_retX1) * 0.5f + s_tgtDX, rcy = (s_retY0 + s_retY1) * 0.5f + s_tgtDY;
                bool haveRet = Environment.TickCount64 - Volatile.Read(ref s_retTicks) < 300;
                s_lblFromX = jx; s_lblFromY = jy;
                s_lblToX = haveRet ? rcx + cfg.BattleLabelsOffsetX : 960f; s_lblToY = haveRet ? rcy + cfg.BattleLabelsOffsetY : 600f;
                s_lblScale = Math.Clamp(cfg.BattleLabelsScale, 0.3f, 1.5f);
            }
        }

        /// <summary>Render thread: a primitive drawn outside the 2D layers. Returns false to drop it.</summary>
        private bool BattlePrim(nint caller, int stride, nint v, int n, ref nint a)
        {
            if (!s_battleUiOn || caller == 0) return true;
            var cfg = _configuration;
            if (Array.IndexOf(s_targetCallers, caller) >= 0)
            {
                // remember where the game drew the circle (for the target search), then move it
                for (int i = 0; i < n && i < 4096; i++)
                {
                    float* q = (float*)(v + i * stride);
                    if (q[0] < s_rfX0) s_rfX0 = q[0]; if (q[1] < s_rfY0) s_rfY0 = q[1];
                    if (q[0] > s_rfX1) s_rfX1 = q[0]; if (q[1] > s_rfY1) s_rfY1 = q[1];
                }
                if (!cfg.BattleMoveTargetCircle || (s_tgtDX == 0 && s_tgtDY == 0)) return true;
                nint c = ArenaCopy(v, n * stride);
                if (c == 0) return true;
                float dx = s_tgtDX, dy = s_tgtDY;
                for (int i = 0; i < n; i++) { float* q = (float*)(c + i * stride); q[0] += dx; q[1] += dy; }
                a = c;
                return true;
            }
            if (caller == s_labelsCaller || caller == s_iconsCaller)
            {
                if (cfg.BattleCommandLabels == BattleLabelsMode.Vanilla) return true;
                // v0.20.43: the same functions also draw the bottom bar (Analyze / Target / ...) and the "Lv" of the
                // enemy banner - only what sits around Joker (the command ring) is moved or hidden
                float mx = 0, my = 0;
                for (int i = 0; i < n; i++) { float* q = (float*)(v + i * stride); mx += q[0]; my += q[1]; }
                mx /= n; my /= n;
                float rx = mx - s_lblFromX, ry = my - s_lblFromY, r = cfg.BattleLabelsRadius;
                bool ring = my > 250f && my < 985f && rx * rx + ry * ry < r * r;
                if (!ring) return true;
                if (cfg.BattleCommandLabels == BattleLabelsMode.Hidden) return false;
                nint c = ArenaCopy(v, n * stride);
                if (c == 0) return true;
                float fx = s_lblFromX, fy = s_lblFromY, tx = s_lblToX, ty = s_lblToY, s = s_lblScale;
                for (int i = 0; i < n; i++) { float* q = (float*)(c + i * stride); q[0] = tx + (q[0] - fx) * s; q[1] = ty + (q[1] - fy) * s; }
                a = c;
                return true;
            }
            return true;
        }

        /// <summary>end of a 2D frame: publish the circle's box of this frame</summary>
        private void BattleFrameEnd()
        {
            if (s_rfX1 > s_rfX0)
            {
                s_retX0 = s_rfX0; s_retY0 = s_rfY0; s_retX1 = s_rfX1; s_retY1 = s_rfY1;
                Volatile.Write(ref s_retTicks, Environment.TickCount64);
            }
            s_rfX0 = s_rfY0 = float.MaxValue; s_rfX1 = s_rfY1 = float.MinValue;
        }
    }
}
