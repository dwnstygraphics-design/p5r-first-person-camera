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
using System.Runtime.InteropServices;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// First-person speech bubble (v0.20.34, reworked v0.20.35).
    /// The game's own dialogue window (layers 75/77/78: box 0x1693010, name plate 0x16920D0, text 0x16BCE10, next-arrow
    /// 0x16BCC80) keeps running untouched; only its vertices are changed:
    ///  - speaker's head on screen  -> the window is drawn half size beside the head (the "bubble"), portrait hidden
    ///  - speaker not on screen     -> the normal bottom text box and the speaker's portrait, like vanilla
    ///  - in between both cross-fade (vertex alpha), so turning towards / away from the speaker is smooth.
    /// Answer choices use the same text function on layers 82/84 - those are never touched.
    /// UI space is 1920x1080 (measured v0.20.33).
    /// </summary>
    public unsafe partial class Mod
    {
        private const float BoxPivotX = 975f, BoxPivotY = 909f, BoxW = 1060f, BoxH = 430f;
        private const long PortraitRva = 0x1625910;

        private static volatile bool s_bubbleOn;               // first person + option on + dialogue open
        private static float s_bubbleCX = 960f, s_bubbleCY = 780f, s_bubbleScale = 0.5f;
        private static float s_bubbleK;                         // 0 = bottom box + portrait, 1 = bubble at the head
        private static volatile int s_speakerChara;
        private static long s_dialogTicks;
        private static int s_alphaByte = 3, s_alphaVotes;       // which byte of the vertex colour is alpha (auto-detected)

        private nint _spkHead; private int _spkChara = -1; private long _spkSearchTicks;
        private bool _bubbleHaveC; private float _bcx, _bcy, _bk; private long _bubbleTs;
        private Vector3 _anchorW; private bool _haveAnchorW; private bool _dialogWasOpen; private int _bubbleSide;
        private long _bubbleLogTicks; private string _spkName = "";

        [DllImport("user32")] private static extern nint FindWindowW([MarshalAs(UnmanagedType.LPWStr)] string cls, nint title);
        [DllImport("user32")] private static extern bool GetClientRect(nint h, out RECTI r);
        [StructLayout(LayoutKind.Sequential)] private struct RECTI { public int L, T, R, B; }
        private nint _gameWnd; private float _aspect = 16f / 9f; private long _aspectTicks;

        /// <summary>Game thread, after the final view of the frame is known.</summary>
        private void UpdateBubble(nint scene, in Matrix4x4 view)
        {
            var cfg = _configuration;
            long now = Environment.TickCount64;
            long ts = System.Diagnostics.Stopwatch.GetTimestamp();
            float dt = _bubbleTs == 0 ? 0f : Math.Clamp((ts - _bubbleTs) / (float)System.Diagnostics.Stopwatch.Frequency, 0f, 0.1f);
            _bubbleTs = ts;
            bool dialog = now - Volatile.Read(ref s_dialogTicks) < 500;
            if (!s_fpUi || !cfg.FirstPersonUi || !cfg.SpeechBubble || !dialog)
            {
                s_bubbleOn = false; _bubbleHaveC = false; _bk = 0f; s_bubbleK = 0f; _spkChara = -1; _spkHead = 0;
                _haveAnchorW = false; _dialogWasOpen = false; _bubbleSide = 0;
                return;
            }
            s_bubbleOn = true;
            float scale = Math.Clamp(cfg.SpeechBubbleScale, 0.25f, 1f);
            s_bubbleScale = scale;

            if (now - _aspectTicks > 2000)
            {
                _aspectTicks = now;
                if (_gameWnd == 0) _gameWnd = FindWindowW("p5r", 0);
                if (_gameWnd != 0 && GetClientRect(_gameWnd, out var r) && r.R > 0 && r.B > 0) _aspect = (r.R - r.L) / (float)(r.B - r.T);
            }

            // ---- who is speaking (sticky per speaker, so the bubble never hops between people) ----
            int chara = now - Volatile.Read(ref s_speakerTicks) < 600 ? s_speakerChara : 0;
            bool lostHead = _spkHead != 0 && !Gfd.NodeOk(_spkHead);
            if (chara != _spkChara || lostHead || (_spkHead == 0 && now - _spkSearchTicks > 1000))
            {
                nint before = _spkHead;
                _spkChara = chara; _spkSearchTicks = now;
                _spkHead = FindSpeakerHead(chara, view);
                if (_spkHead != before) { _haveAnchorW = false; _bubbleHaveC = false; _bubbleSide = 0; }   // new speaker: the bubble jumps there, no slide
            }

            float bw = BoxW * scale, bh = BoxH * scale;
            bool visible = false; float tx = _bcx, ty = _bcy;
            nint cam = Gfd.Readable(scene + Gfd.SCENE_CAMERA, 8) ? *(nint*)(scene + Gfd.SCENE_CAMERA) : 0;
            float fovy = cam != 0 ? Gfd.Safe<float>(cam + Gfd.CAMERA_FOVY) : 45f;
            if (_spkHead != 0 && Gfd.NodeOk(_spkHead) && fovy > 1f && fovy < 170f)
            {
                // v0.20.36: anchored to a steadied world point (head bob / idle animation filtered out); it still
                // moves on screen when the camera turns - it is attached to the person, not to the screen
                Vector3 headNow = Gfd.NodeWorldPos(_spkHead) + new Vector3(0, cfg.SpeechBubbleHeadUp, 0);
                float steady = Math.Max(0f, cfg.SpeechBubbleSteadiness);
                if (!_haveAnchorW || steady < 0.01f || Vector3.Distance(_anchorW, headNow) > 80f) { _anchorW = headNow; _haveAnchorW = true; }
                else _anchorW = Vector3.Lerp(_anchorW, headNow, 1f - MathF.Exp(-dt / steady));
                Vector3 v = Vector3.Transform(_anchorW, view);
                if (v.Z < -1f)
                {
                    float th = MathF.Tan(fovy * MathF.PI / 360f);
                    float nx = v.X / (-v.Z) / (th * _aspect), ny = v.Y / (-v.Z) / th;
                    float hx = (nx * 0.5f + 0.5f) * 1920f, hy = (0.5f - ny * 0.5f) * 1080f;
                    if (MathF.Abs(nx) < 0.92f && MathF.Abs(ny) < 0.92f)
                    {
                        visible = true;
                        // head half-width on screen (~14 units), so the bubble starts beside the face, never on it
                        float headPx = 14f / (-v.Z) / th * 540f;
                        float gap = cfg.SpeechBubbleGap + headPx;
                        // v0.20.37: the side is chosen once per speaker and kept (only switches near the screen edge)
                        if (_bubbleSide == 0 || !_bubbleHaveC) _bubbleSide = cfg.SpeechBubbleSide == BubbleSide.Left ? -1 : cfg.SpeechBubbleSide == BubbleSide.Right ? 1 : (hx < 1920f * 0.6f ? 1 : -1);
                        else if (cfg.SpeechBubbleSide == BubbleSide.Auto)
                        {
                            if (_bubbleSide > 0 && hx > 1920f * 0.82f) _bubbleSide = -1;
                            else if (_bubbleSide < 0 && hx < 1920f * 0.18f) _bubbleSide = 1;
                        }
                        float side = _bubbleSide;
                        // the window art is not centred on the pivot: 657 units to its left edge, 802 to its right (tail)
                        tx = side > 0 ? hx + gap + (BoxPivotX - 318f) * scale : hx - gap - (1777f - BoxPivotX) * scale;
                        ty = hy - bh * 0.35f + cfg.SpeechBubbleOffsetY;
                    }
                }
            }
            tx = Math.Clamp(tx, (BoxPivotX - 318f) * scale + 10f, 1920f - (1777f - BoxPivotX) * scale - 10f);
            ty = Math.Clamp(ty, bh * 0.5f + 20f, 1080f - bh * 0.5f - 20f);
            if (visible)
            {
                _bcx = tx; _bcy = ty; _bubbleHaveC = true;   // steadiness comes from the world anchor; no screen lag
            }
            // a conversation that opens with the speaker in view starts directly with the bubble (no box first)
            if (!_dialogWasOpen) { _dialogWasOpen = true; _bk = visible ? 1f : 0f; }
            // fade (the bubble stays where it was while it fades out)
            float fade = Math.Max(0.02f, cfg.SpeechBubbleFadeTime);
            _bk = visible ? MathF.Min(1f, _bk + dt / fade) : MathF.Max(0f, _bk - dt / fade);
            s_bubbleCX = _bcx; s_bubbleCY = _bcy;
            s_bubbleK = _bk * _bk * (3f - 2f * _bk);

            if (cfg.DebugLog && now - _bubbleLogTicks > 2000)
            {
                _bubbleLogTicks = now;
                Log($"[bubble] speaker chara {chara} '{_spkName}' head 0x{_spkHead:X} visible {visible} k {_bk:F2} centre ({_bcx:F0},{_bcy:F0}) alphaByte {s_alphaByte} aspect {_aspect:F2}");
            }
        }

        /// <summary>
        /// v0.20.37: every visible head in the scene gets its own model root (the highest ancestor that contains no other
        /// head) and a model id = the most frequent "cDDDD" token among that model's node names. The bust-up character
        /// (Ryuji 2 = c0002, Kawakami 109 = c1009) is matched to that id; only without a match the character nearest the
        /// view centre is used. Distances are real 3D distances from the camera.
        /// </summary>
        private nint FindSpeakerHead(int chara, in Matrix4x4 view)
        {
            string want = chara > 1 ? (chara >= 100 && chara < 200 ? $"c{1000 + chara - 100:D4}" : $"c{chara:D4}") : "";
            string want2 = chara > 1 ? $"c{chara:D4}" : "";
            Matrix4x4.Invert(view, out var inv);
            Vector3 eye = inv.Translation;
            nint ownHead = _headNode != 0 ? _headNode : _lookHead;
            nint bestNamed = 0, best = 0; float bestNamedScore = float.MaxValue, bestScore = float.MaxValue;
            string bestName = "", namedName = "";
            var seen = new List<string>();
            for (int slot = 0; slot < 2; slot++)
            {
                nint h = Hierarchy(slot);
                if (h == 0 || !Gfd.Readable(h, 0x120)) continue;
                foreach (var (head, model, rootName) in SceneHeads(h))
                {
                    if (head == ownHead || !ChainVisible(head)) continue;
                    if (model.StartsWith("c0001", StringComparison.OrdinalIgnoreCase)) continue;   // Joker
                    Vector3 wp = Gfd.NodeWorldPos(head);
                    float d3 = Vector3.Distance(wp, eye);
                    if (d3 < 40f) continue;                                                       // at the camera: Joker's own models
                    Vector3 v = Vector3.Transform(wp, view);
                    bool front = v.Z < -1f;
                    float off = front ? MathF.Sqrt(v.X * v.X + v.Y * v.Y) / -v.Z : 10f;            // distance from the view centre
                    float score = off * 400f + d3 * 0.2f;
                    if (seen.Count < 24) seen.Add($"{(model.Length > 0 ? model : "?" + rootName)}@{d3:F0}{(front ? "" : "(behind)")}");
                    bool named = want.Length > 0 && (model.StartsWith(want, StringComparison.OrdinalIgnoreCase) || model.StartsWith(want2, StringComparison.OrdinalIgnoreCase));
                    if (named && score < bestNamedScore) { bestNamedScore = score; bestNamed = head; namedName = model; }
                    if (front && d3 < 1500f && score < bestScore) { bestScore = score; best = head; bestName = model; }
                }
            }
            if (_configuration.DebugLog) Log($"[bubble] speaker search for chara {chara} (model {want}): candidates [{string.Join(", ", seen)}] -> {(bestNamed != 0 ? namedName + " (bust-up match)" : bestName + " (nearest to view centre)")}");
            if (bestNamed != 0) { _spkName = namedName + " (bust-up match)"; return bestNamed; }
            // a bust-up character that is not in the scene (or not identifiable): no head -> the normal text box
            if (want.Length > 0 && !_configuration.SpeechBubbleGuessSpeaker) { _spkName = "(bust-up character not found)"; return 0; }
            _spkName = bestName + (best != 0 ? " (nearest to view centre)" : "");
            return best;
        }

        /// <summary>All "Bip01 Head" nodes of a hierarchy with their model id and model root name.</summary>
        private static List<(nint head, string model, string rootName)> SceneHeads(nint hierarchy)
        {
            // one walk: remember each node's parent chain via depth-indexed path
            var heads = new List<(nint head, nint[] path)>();
            var path = new nint[64];
            Gfd.WalkNodes(hierarchy, (n, d) =>
            {
                if (d >= 64) return Gfd.Walk.SkipChildren;
                path[d] = n;
                if (Gfd.NodeName(n) == "Bip01 Head") heads.Add((n, path[..(d + 1)]));
                return Gfd.Walk.Continue;
            }, 80000);
            var result = new List<(nint, string, string)>();
            foreach (var (head, p) in heads)
            {
                // model root: the highest ancestor (below the hierarchy) whose subtree holds no other head
                nint root = head;
                for (int i = p.Length - 2; i >= 1; i--)
                {
                    nint anc = p[i];
                    bool shared = false;
                    foreach (var (h2, p2) in heads) if (h2 != head && p2.Length > i && p2[i] == anc) { shared = true; break; }
                    if (shared) break;
                    root = anc;
                }
                // model id: most frequent cDDDD token in the model's node names
                var count = new Dictionary<string, int>();
                Gfd.WalkNodes(root, (n, d) =>
                {
                    string nm = Gfd.NodeName(n);
                    for (int i = 0; i + 5 <= nm.Length; i++)
                    {
                        if ((nm[i] == 'c' || nm[i] == 'C') && char.IsDigit(nm[i + 1]) && char.IsDigit(nm[i + 2]) && char.IsDigit(nm[i + 3]) && char.IsDigit(nm[i + 4])
                            && (i + 5 == nm.Length || !char.IsDigit(nm[i + 5])))
                        {
                            string t = "c" + nm.Substring(i + 1, 4);
                            count[t] = count.TryGetValue(t, out int c) ? c + 1 : 1;
                            break;
                        }
                    }
                    return Gfd.Walk.Continue;
                }, 4000);
                string model = count.Count > 0 ? count.OrderByDescending(k => k.Value).First().Key : "";
                string rn = Gfd.NodeName(root);
                result.Add((head, model, rn.Length > 24 ? rn[..24] : rn));
            }
            return result;
        }

        // ---- render thread ----
        private const int ArenaSize = 4 << 20;
        private readonly nint[] _arena = new nint[3];
        private int _arenaIdx, _arenaOff;

        private nint ArenaCopy(nint v, int bytes)
        {
            if (_arena[0] == 0) for (int i = 0; i < 3; i++) _arena[i] = (nint)NativeMemory.Alloc(ArenaSize);
            if (_arenaOff + bytes > ArenaSize) return 0;
            nint dst = _arena[_arenaIdx] + _arenaOff;
            _arenaOff += (bytes + 15) & ~15;
            Buffer.MemoryCopy((void*)v, (void*)dst, bytes, bytes);
            return dst;
        }

        private static void ScaleAlpha(nint buf, int n, int stride, float f)
        {
            if (stride != 16 && stride != 24) return;
            int ab = s_alphaByte;
            for (int i = 0; i < n; i++)
            {
                byte* c = (byte*)(buf + i * stride + 12);
                c[ab] = (byte)(c[ab] * f);
            }
        }

        /// <summary>
        /// Decides how one primitive is drawn. a = first draw (original pointer or a faded copy), b = second draw
        /// (the moved bubble copy); 0 = not drawn.
        /// </summary>
        private void PrimPlan(int fn, int stride, nint v, int n, out nint a, out nint b)
        {
            a = v; b = 0;
            nint cb = t_curCb;
            bool hiddenStat = false;
            try
            {
                if (!s_fpUi || v == 0 || n <= 0) return;
                if (cb == 0)
                {
                    nint probe = s_battleProbeCaller;
                    if (probe == 0 && !s_battleUiOn) return;
                    nint caller = PrimCaller();
                    if (probe != 0)
                    {
                        s_probeTotal++;
                        if (caller == probe) { s_probeHits++; a = 0; hiddenStat = true; return; }
                    }
                    if (!BattlePrim(caller, stride, v, n, ref a)) { a = 0; hiddenStat = true; }
                    return;
                }
                nint gb = _gameBase;
                int layer = t_curLayer;
                bool dlgWin = (layer == 75 || layer == 77 || layer == 78)
                              && (cb == gb + 0x1693010 || cb == gb + 0x16920D0 || cb == gb + 0x16BCE10 || cb == gb + 0x16BCC80);
                bool portrait = cb == gb + (nint)PortraitRva && t_curChara != 1;     // Joker's own bust-up (answer choices) always stays
                var cfg = _configuration;
                if (!cfg.FirstPersonUi) return;

                if (dlgWin)
                {
                    if (fn == 1 && s_alphaVotes < 64) DetectAlphaByte(v, n);
                    if (!cfg.SpeechBubble)
                    {
                        if (cfg.HideDialogueBox) { a = 0; hiddenStat = true; }
                        return;
                    }
                    // first frame(s) of a conversation: nothing until the bubble knows where the speaker is.
                    // v0.20.38: only while the normal dialogue window has just opened - other boxes (Joker's thought
                    // bubble when sleeping, ...) use the same text function without it and are drawn as normal
                    if (!s_bubbleOn)
                    {
                        if (Environment.TickCount64 - Volatile.Read(ref s_dialogTicks) < 300) { a = 0; hiddenStat = true; }
                        return;
                    }
                    float k = s_bubbleK;
                    bool boxOut = cfg.TextBoxWhenSpeakerNotInView;
                    int bytes = n * stride;
                    if (bytes > ArenaSize / 8) return;
                    // bottom box, fading out as the bubble fades in
                    if (k >= 0.999f || !boxOut) a = 0;
                    else if (k > 0.001f) { a = ArenaCopy(v, bytes); if (a != 0) ScaleAlpha(a, n, stride, 1f - k); else a = v; }
                    // bubble copy at the head
                    if (k > 0.001f)
                    {
                        b = ArenaCopy(v, bytes);
                        if (b != 0)
                        {
                            float s = s_bubbleScale, cx = s_bubbleCX, cy = s_bubbleCY;
                            for (int i = 0; i < n; i++)
                            {
                                float* q = (float*)(b + i * stride);
                                q[0] = cx + (q[0] - BoxPivotX) * s;
                                q[1] = cy + (q[1] - BoxPivotY) * s;
                            }
                            if (k < 0.999f) ScaleAlpha(b, n, stride, k);
                        }
                    }
                    return;
                }

                if (portrait && cfg.Portraits != PortraitMode.AlwaysShown)
                {
                    // "only when the speaker is not in view": the portrait shows exactly when the bottom box shows
                    float k = cfg.Portraits == PortraitMode.AlwaysHidden || !cfg.SpeechBubble || !cfg.TextBoxWhenSpeakerNotInView ? 1f
                            : (s_bubbleOn ? s_bubbleK : 1f);
                    if (k >= 0.999f) { a = 0; hiddenStat = true; return; }
                    if (k > 0.001f)
                    {
                        if (stride == 36) { if (k > 0.5f) { a = 0; hiddenStat = true; } return; }
                        nint c = ArenaCopy(v, n * stride);
                        if (c != 0) { ScaleAlpha(c, n, stride, 1f - k); a = c; }
                    }
                }
            }
            catch { a = v; b = 0; }
            finally { PrimStat(fn, stride, v, n, hiddenStat); }
        }

        /// <summary>The box shapes are opaque black: the colour byte that is 0xFF while the other three are 0 is alpha.</summary>
        private static void DetectAlphaByte(nint v, int n)
        {
            for (int i = 0; i < n && i < 16; i++)
            {
                byte* c = (byte*)(v + i * 16 + 12);
                int ff = -1, zeros = 0;
                for (int j = 0; j < 4; j++) { if (c[j] == 0xFF) ff = j; else if (c[j] == 0) zeros++; }
                if (ff >= 0 && zeros == 3) { s_alphaByte = ff; s_alphaVotes++; return; }
            }
        }

        /// <summary>end of a 2D frame: rotate the vertex arenas (the GPU may still read the last two)</summary>
        private void BubbleFrameEnd()
        {
            _arenaIdx = (_arenaIdx + 1) % 3; _arenaOff = 0;
        }
    }
}
