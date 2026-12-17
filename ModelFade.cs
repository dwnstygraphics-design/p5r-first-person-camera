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

using Reloaded.Memory.SigScan.ReloadedII.Interfaces;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// Joker's body disappearing in first person (attic, city), but not in the cafe or classroom.
    ///
    /// Cause (found in P5R.exe): the engine fades whole models. Each GFD Mesh (one per model instance, object id 2) has
    /// fade bits in its flags (Mesh+0x20, bits 17/18 = 0x60000). The per-model draw function 0x14018D880 (stored as
    /// the render callback of every mesh at 0x14018A61B) copies that state onto every geometry piece right before
    /// drawing (geometry post-transparency bit 0x20000 / transparency 0x10000) and remembers it with Mesh bit 19
    /// (0x80000); when the fade bits are gone it clears the pieces again. The fade is decided from the game's OWN
    /// camera, which in the attic and the city follows right behind Joker (so Joker fades) while in the cafe and the
    /// classroom it is fixed far away (no fade). In first person the player looks through Joker's eyes, but the game
    /// still fades him for its third-person camera.
    /// Clearing the geometry bit (v0.10..v0.17) could never win: the draw function re-applies it every frame.
    ///
    /// Fix: hook the draw function. Only for Joker's own model and only while first person is drawing, the fade bits
    /// are hidden from the draw call and put back right after it, so the game's own fade state, events, scripted
    /// fades and every other model are left exactly as they are.
    /// </summary>
    public unsafe partial class Mod
    {
        [Function(CallingConventions.Microsoft)]
        public delegate void MeshDrawFn(int pass, nint mesh);
        private IHook<MeshDrawFn>? _meshDrawHook;

        public const int MESH_FLAGS = 0x20, MESH_HIERARCHY = 0x28;
        private const uint MESH_FADE = 0x60000;

        private static volatile nint s_fpMesh;      // Joker's mesh while first person is drawing, else 0
        private nint _meshForHead, _meshCached;
        private int _fadeBypassCount;
        private long _fadeLogTicks;

        // v0.20: on. Covers roadmap step 2 (Joker's body) and the camera-proximity fade of every other model.
        private const bool EnableModelFadeBypass = true;

        private void InstallMeshDrawHook(IStartupScanner scanner, nint baseAddr)
        {
            if (!EnableModelFadeBypass) return;
            scanner.AddMainModuleScan("48 8B C4 53 56 41 56 48 81 EC A0 00 00 00 8B 72 20 48 8B DA 44 8B F1 0F BA E6 0A", res =>
            {
                if (!res.Found) { Log("Model draw function not found - Joker may fade out in first person"); return; }
                _meshDrawHook = _hooks!.CreateHook<MeshDrawFn>(MeshDraw, baseAddr + res.Offset).Activate();
                Log($"Hooked model draw @ 0x{baseAddr + res.Offset:X}");
            });
        }

        // v0.20: while first person is drawing, EVERY model is drawn solid (NPCs, props, food, Joker himself).
        // The game fades models near its own third-person camera; in first person that camera is not where the player
        // looks from, so people and objects in front of you turned see-through. Set by MaintainVisibility.
        private static volatile bool s_noFadeAll;
        private static int s_bypassAll;

        private const uint GEOM_TRANSPARENT = 0x30000;
        private const int MAT_FLAGS2 = 0x54;              // material flags tested by the piece submission
        private const uint MAT_OUTLINE = 0x8000;           // 0x14019C779: queue the cartoon-outline nodes
        private const int MAT_COLOR = 0xB8;                // material constant colour RGBA (alpha = low byte)
        private const uint MESH_CLOSE_HIDE = 0x20;         // mesh: skip own geometry (set by the game right next to a character)
        private const int GEOM_COLOR_MASK = 0x158;         // geometry colour write mask (0xF = RGBA), set by 0x14019D0D0

        // Shadow / depth passes: the submission routine special-cases pass 0xF00004 / 0xF00005 (no material extensions).
        // The head is drawn in those so Joker's shadow keeps its head. Pass ids actually seen are logged once.
        private static bool IsShadowPass(int pass) => pass == 0xF00004 || pass == 0xF00005;
        private readonly HashSet<int> _passesSeen = new();
        private bool _headMissLogged;
        private void NotePass(int pass)
        {
            if (_passesSeen.Count < 32 && _passesSeen.Add(pass))
                Log($"Joker's model drawn in pass 0x{pass:X}{(IsShadowPass(pass) ? " (treated as shadow: head drawn)" : " (head hidden)")}");
        }

        // motion-blur copies of a model (pieces named "Blur..."): the game's speed-blur afterimages; their materials
        // and transparency are left exactly as the game sets them
        private readonly Dictionary<nint, (nint Hier, HashSet<nint> Mats, HashSet<nint> Geoms, string Name)> _blurCache = new();
        private (HashSet<nint> Mats, HashSet<nint> Geoms, string Name) BlurInfo(nint mesh)
        {
            nint h = Gfd.Safe<nint>(mesh + MESH_HIERARCHY);
            if (_blurCache.TryGetValue(mesh, out var c) && c.Hier == h) return (c.Mats, c.Geoms, c.Name);
            if (_blurCache.Count > 1024) _blurCache.Clear();
            var mats = new HashSet<nint>(); var geoms = new HashSet<nint>(); string name = "";
            if (h != 0)
                Gfd.WalkNodes(h, (nd, d) =>
                {
                    string nm = Gfd.NodeName(nd);
                    if (name == "" && nm.Length > 5 && nm[0] == 'c' && char.IsDigit(nm[1]) && nm.Contains('_')) name = nm;
                    if (nm.IndexOf("blur", StringComparison.OrdinalIgnoreCase) < 0) return Gfd.Walk.Continue;
                    nint obj = *(nint*)(nd + Gfd.NODE_OBJECT_HEAD);
                    for (int i = 0; obj != 0 && i < 16 && Gfd.Readable(obj, 0x68); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                        if (*(int*)obj == 4) { geoms.Add(obj); nint m = *(nint*)(obj + 0x60); if (m != 0) mats.Add(m); }
                    return Gfd.Walk.Continue;
                }, 3000);
            _blurCache[mesh] = (h, mats, geoms, name);
            return (mats, geoms, name);
        }

        private const uint GEOM_TRANSPARENT_ALL = 0x30000;   // geometry transparency (0x10000) / post-transparency (0x20000)

        private void MeshDraw(int pass, nint mesh)
        {

            nint fp = s_fpMesh;
            if (mesh != 0 && (s_noFadeAll || (fp != 0 && mesh == fp)) && Gfd.Readable(mesh + MESH_FLAGS, 0x20))
            {
                uint f = *(uint*)(mesh + MESH_FLAGS);
                uint fade = f & MESH_FADE;

                // v0.20.2: also the pieces themselves. Some fades (party members following you) put the geometry into
                // the transparency pass without (or besides) the mesh fade bits. For this draw call only, every piece
                // of the model is drawn solid; its exact flags are put back right after.
                // v0.20.7: Joker's own model only gets the fade-bit strip (his pieces/materials are left alone: the
                // per-frame visibility code writes the same flag words from the update thread -> flicker)
                bool own = fp != 0 && mesh == fp;
                var blurInfo = BlurInfo(mesh);
                // v0.20.9: afterimages. Dashing creates extra copies of Joker's model ("c0001...") that the game fades
                // out; forcing them solid left lingering silhouettes and a "flickering" double body. The real Joker is
                // the model the camera is attached to; every other c0001 model is drawn exactly as the game wants.
                // v0.20.10: only characters (models with a "c####_" node: NPCs, party, Joker) are touched. Unnamed meshes
                // are effects and dash afterimages - the trace showed the game fading exactly those - and are always
                // drawn as the game wants. Joker copies other than the camera's model are afterimages too.
                if (!own && (blurInfo.Name == "" || (fp != 0 && blurInfo.Name.StartsWith("c0001", StringComparison.Ordinal))))
                {
                    _meshDrawHook!.OriginalFunction(pass, mesh);
                    return;
                }
                nint arr = own ? 0 : *(nint*)(mesh + 0x38);
                int n = 0;
                nint* geo = stackalloc nint[64];
                uint* saved = stackalloc uint[64];
                if (arr != 0 && Gfd.Readable(arr + 8, 0x10))
                {
                    int count = *(int*)(arr + 8);
                    nint data = *(nint*)(arr + 0x10);
                    if (count > 0 && count <= 64 && Gfd.Readable(data, count * 8))
                        for (int i = 0; i < count; i++)
                        {
                            nint g = ((nint*)data)[i];
                            if (g == 0 || !Gfd.Readable(g, 0x24) || *(int*)g != 4) continue;
                            if (blurInfo.Geoms.Contains(g)) continue;              // speed-blur afterimages stay transparent
                            uint gf = *(uint*)(g + 0x20);
                            if ((gf & GEOM_TRANSPARENT) == 0) continue;
                            geo[n] = g; saved[n] = gf; n++;
                            *(uint*)(g + 0x20) = gf & ~GEOM_TRANSPARENT;
                        }
                }

                // v0.20.11: the fade AMOUNT (material alpha, material+0xB8) is NOT read while this draw call runs.
                // The draw call only queues commands: 0x14019C660 allocates a 0x50-byte node per piece
                // (0x14019DC40) and links it into a per-pass list (0x1401E1990, double-buffered by frame); the
                // material colour is read later when that list is executed. v0.20.5..v0.20.10 wrote alpha 255 here
                // and put the game's alpha back right after the call - i.e. BEFORE the queued draw read it, so the
                // result depended on timing -> flicker / pieces missing up close (and Joker's own body flickering).
                // Now the alpha stays at 255 for as long as first person keeps the model solid; it is only given
                // back to the game when first person stops (ReleaseForcedMaterials) or the game ends the fade.
                // Geometry flags (transparency / Hidden) ARE read at queue time (0x14019C660 tests them before
                // allocating the node), so those keep the per-draw save/restore.
                int nm = 0;
                if (fade != 0) nm = ForceMaterialsOpaque(mesh, blurInfo.Mats);
                else DropForcedMaterials(mesh);
                if (_configuration.DebugLog) NoteCharacterFade(mesh, f, n, nm, _lastGameColor);

                // v0.20.11: Joker's own motion-blur pieces ("Blur_body kai051", "Blur_hair ...", "Blur_face ..." in the
                // log's geometry list - "Blur_body" was listed as VISIBLE). They are skinned copies of the body that
                // trail behind the bones when Joker moves; in third person they sit behind him, in first person they
                // are drawn around the camera on top of the real body -> the flickering body and the silhouette that
                // lingers after moving/dashing, and the doubled arms in his shadow. Hidden (Hidden flag, read at queue
                // time) for this draw call in every pass, only for Joker's own model while first person is drawing.
                int nb = 0;
                nint* blurHidden = stackalloc nint[16];
                if (own && _configuration.HideOwnMotionBlur)
                    foreach (var g in blurInfo.Geoms)
                    {
                        if (nb >= 16) break;
                        if (!Gfd.Readable(g, 0x24) || *(int*)g != 4) continue;
                        uint gf = *(uint*)(g + 0x20);
                        if ((gf & Visibility.HIDDEN) != 0) continue;
                        *(uint*)(g + 0x20) = gf | Visibility.HIDDEN;
                        blurHidden[nb++] = g;
                    }
                if (nb > 0 && !_blurHideLogged) { _blurHideLogged = true; Log($"First person: {nb} motion-blur piece(s) of Joker's model hidden (were drawn around the camera)"); }

                // v0.20.6: Joker's head hidden for this draw call only, and not in the shadow pass
                int nh = 0;
                nint* heads = stackalloc nint[32];
                uint* headSaved = stackalloc uint[32];
                bool useMask = _configuration.HeadColorMaskExperiment;
                // v0.20.12: head shadow. The shadow is NOT a separate draw call: Joker is only ever drawn in pass 0xF00001
                // and the piece submission 0x14019C660 queues the shadow-caster node itself (list 0x10 with the
                // geometry's second material +0x148, 0x14019C999) next to the colour node. The Hidden flag skips the
                // whole submission -> no head in the shadow. Instead the head is drawn the way the game draws its own
                // depth-only pre-pass (fade path at 0x14018DA6B): colour mask 0 (queued as a state command at
                // 0x14019CA0F, so it is captured at queue time) and material flag 0x8000 cleared, which skips the
                // cartoon-outline nodes (0x14019C779) - that outline was the flat blue hair shell of v0.20.7.
                int nhm = 0;
                nint* headMats = stackalloc nint[16];
                uint* headMatSaved = stackalloc uint[16];
                if (fp != 0 && mesh == fp && _configuration.HideHead)
                {
                    NotePass(pass);
                    if (!IsShadowPass(pass))
                    {
                        var hp = _visibility.HeadPieces;
                        // only pieces of THIS model's live geometry array (never a stale snapshot entry)
                        nint harr = *(nint*)(mesh + 0x38);
                        int hc = harr != 0 && Gfd.Readable(harr + 8, 0x10) ? *(int*)(harr + 8) : 0;
                        nint hdata = hc > 0 ? *(nint*)(harr + 0x10) : 0;
                        if (hc > 64 || (hc > 0 && !Gfd.Readable(hdata, hc * 8))) hc = 0;
                        for (int i = 0; i < hc && nh < 32 && hp.Length > 0; i++)
                        {
                            nint g = ((nint*)hdata)[i];
                            if (g == 0 || Array.IndexOf(hp, g) < 0) continue;
                            if (!Gfd.Readable(g, GEOM_COLOR_MASK + 4) || *(int*)g != 4) continue;
                            if (useMask)
                            {
                                // depth only, no colour: invisible to the camera, but still in the (depth) shadow map
                                headSaved[nh] = *(uint*)(g + GEOM_COLOR_MASK);
                                *(uint*)(g + GEOM_COLOR_MASK) = 0;
                                nint hm = *(nint*)(g + 0x60);
                                if (hm != 0 && nhm < 16 && Gfd.Readable(hm + MAT_FLAGS2, 4))
                                {
                                    bool seen = false;
                                    for (int k = 0; k < nhm; k++) if (headMats[k] == hm) { seen = true; break; }
                                    uint mf = *(uint*)(hm + MAT_FLAGS2);
                                    if (!seen && (mf & MAT_OUTLINE) != 0)
                                    {
                                        headMats[nhm] = hm; headMatSaved[nhm] = mf; nhm++;
                                        *(uint*)(hm + MAT_FLAGS2) = mf & ~MAT_OUTLINE;
                                    }
                                }
                            }
                            else
                            {
                                uint gf = *(uint*)(g + 0x20);
                                if ((gf & Visibility.HIDDEN) != 0) continue;
                                *(uint*)(g + 0x20) = gf | Visibility.HIDDEN;
                            }
                            heads[nh++] = g;
                        }
                    }
                }

                if (fp != 0 && mesh == fp && nh == 0 && !IsShadowPass(pass) && _visibility.HeadPieces.Length > 0 && !_headMissLogged)
                { _headMissLogged = true; Log("Head pieces not found in Joker's model geometry list - head may stay visible (please report)"); }

                // v0.20.10: right next to a character the game also sets mesh bit 0x20 ("do not draw own geometry",
                // 0x14018D8AF) and toggles it as the distance hovers around its threshold -> flicker. For a fading
                // character it is hidden from this draw call too and put back afterwards.
                uint closeHide = fade != 0 ? (f & MESH_CLOSE_HIDE) : 0;
                if (fade != 0 || n > 0 || nh > 0 || nb > 0)
                {
                    if (fade != 0) *(uint*)(mesh + MESH_FLAGS) = f & ~(MESH_FADE | MESH_CLOSE_HIDE);   // draw opaque and at all
                    _meshDrawHook!.OriginalFunction(pass, mesh);
                    if (fade != 0) *(uint*)(mesh + MESH_FLAGS) |= fade | closeHide; // the game's fade state stays as it was
                    for (int i = 0; i < n; i++)                                    // pieces: exactly as before
                        *(uint*)(geo[i] + 0x20) = (*(uint*)(geo[i] + 0x20) & ~GEOM_TRANSPARENT) | (saved[i] & GEOM_TRANSPARENT);
                    for (int i = 0; i < nb; i++) *(uint*)(blurHidden[i] + 0x20) &= ~Visibility.HIDDEN;
                    for (int i = 0; i < nhm; i++) *(uint*)(headMats[i] + MAT_FLAGS2) |= headMatSaved[i] & MAT_OUTLINE;
                    for (int i = 0; i < nh; i++)                                   // head: as before (third person)
                    {
                        if (useMask) *(uint*)(heads[i] + GEOM_COLOR_MASK) = headSaved[i];
                        else *(uint*)(heads[i] + 0x20) &= ~Visibility.HIDDEN;
                    }
                    _fadeBypassCount++; s_bypassAll++;
                    return;
                }
            }
            _meshDrawHook!.OriginalFunction(pass, mesh);
        }

        // ---- v0.20.11: persistent opaque materials (see MeshDraw) ----
        private readonly object _forcedLock = new();
        private readonly Dictionary<nint, List<(nint Mat, uint Game)>> _forcedMats = new();
        private bool _blurHideLogged;
        private uint _lastGameColor = 0xFFFFFFFF;
        private int _diagForcedDraws, _diagRewrites;
        private long _diagTicks;

        /// <summary>Alpha 255 on every (non-blur) material of a fading model; stays set. Returns materials touched.</summary>
        private int ForceMaterialsOpaque(nint mesh, HashSet<nint>? blur)
        {
            nint marr = *(nint*)(mesh + 0x40);
            if (marr == 0 || !Gfd.Readable(marr + 8, 0x10)) return 0;
            int mc = *(int*)(marr + 8);
            nint mdata = *(nint*)(marr + 0x10);
            if (mc <= 0 || mc > 128 || !Gfd.Readable(mdata, mc * 8)) return 0;
            int touched = 0;
            lock (_forcedLock)
            {
                if (!_forcedMats.TryGetValue(mesh, out var list)) { if (_forcedMats.Count > 256) _forcedMats.Clear(); list = new(); _forcedMats[mesh] = list; }
                _diagForcedDraws++;
                for (int i = 0; i < mc; i++)
                {
                    nint m = ((nint*)mdata)[i];
                    if (m == 0 || !Gfd.Readable(m + MAT_COLOR, 4)) continue;
                    if (blur != null && blur.Contains(m)) continue;
                    uint c = *(uint*)(m + MAT_COLOR);
                    if ((c & 0xFF) == 0xFF) continue;                 // already opaque (ours from last frame, or the game's)
                    // the game wrote a (new) fade value since our last draw: remember it, force opaque again
                    int idx = list.FindIndex(e => e.Mat == m);
                    if (idx >= 0) { list[idx] = (m, c); _diagRewrites++; } else list.Add((m, c));
                    *(uint*)(m + MAT_COLOR) = c | 0xFF;
                    _lastGameColor = c;
                    touched++;
                }
            }
            return touched;
        }

        /// <summary>The game ended this model's fade: its own colour is opaque again, nothing to give back.</summary>
        private void DropForcedMaterials(nint mesh)
        {
            if (_forcedMats.Count == 0) return;
            lock (_forcedLock) _forcedMats.Remove(mesh);
        }

        /// <summary>First person stopped: the game's fade alpha goes back into every material we still hold opaque
        /// (only if the model still exists and nobody changed the value since).</summary>
        private void ReleaseForcedMaterials()
        {
            if (_forcedMats.Count == 0) return;
            lock (_forcedLock)
            {
                foreach (var kv in _forcedMats)
                {
                    if (!Gfd.Readable(kv.Key, 0x48)) continue;
                    nint marr = *(nint*)(kv.Key + 0x40);
                    if (marr == 0 || !Gfd.Readable(marr + 8, 0x10)) continue;
                    int mc = *(int*)(marr + 8);
                    nint mdata = *(nint*)(marr + 0x10);
                    if (mc <= 0 || mc > 128 || !Gfd.Readable(mdata, mc * 8)) continue;
                    foreach (var (m, game) in kv.Value)
                    {
                        bool live = false;
                        for (int i = 0; i < mc; i++) if (((nint*)mdata)[i] == m) { live = true; break; }
                        if (!live || !Gfd.Readable(m + MAT_COLOR, 4)) continue;
                        if (*(uint*)(m + MAT_COLOR) == (game | 0xFF)) *(uint*)(m + MAT_COLOR) = game;
                    }
                }
                _forcedMats.Clear();
            }
        }

        /// <summary>Debug log: how often the game rewrote a fade alpha between two of our draws (0 = no race left).</summary>
        private void ReportForcedMaterials()
        {
            long now = Environment.TickCount64;
            if (now - _diagTicks < 2000) return;
            _diagTicks = now;
            if (_diagForcedDraws > 0) Log($"[opaque] fading-model draws held solid: {_diagForcedDraws}, game alpha rewrites caught: {_diagRewrites}, models held: {_forcedMats.Count}");
            _diagForcedDraws = 0; _diagRewrites = 0;
        }

        // ---- diagnostics (render thread only): what changes on a party member's model when it fades ----
        private readonly Dictionary<nint, (string Name, string Key, int Lines, long Ticks)> _charFade = new();

        private void NoteCharacterFade(nint mesh, uint meshFlags, int transparentPieces, int alphaMats, uint firstColor)
        {
            if (!_charFade.TryGetValue(mesh, out var st))
            {
                if (_charFade.Count > 512) _charFade.Clear();
                string name = "";
                nint h = Gfd.Safe<nint>(mesh + MESH_HIERARCHY);
                if (h != 0)
                    Gfd.WalkNodes(h, (nd, d) =>
                    {
                        string nm = Gfd.NodeName(nd);
                        if (nm.Length > 5 && nm[0] == 'c' && char.IsDigit(nm[1]) && nm.Contains('_')) { name = nm; return Gfd.Walk.Stop; }
                        return Gfd.Walk.Continue;
                    }, 400);
                // party members only (c0002..c0009 - Joker is c0001, enemies/objects use other ids)
                if (!(name.Length > 5 && name.StartsWith("c000") && name[4] >= '2' && name[4] <= '9')) name = "";
                st = (name, "", 0, 0);
                _charFade[mesh] = st;
            }
            if (st.Name == "" || st.Lines >= 150) return;
            long now = Environment.TickCount64;
            if (now - st.Ticks < 100) return;                    // at most ~10 lines/s per model
            string key = $"mesh=0x{meshFlags:X} transp={transparentPieces} materialsWithAlpha={alphaMats} gameColor=0x{firstColor:X8}";
            if (key == st.Key) return;
            _charFade[mesh] = (st.Name, key, st.Lines + 1, now);
            Log($"[fade] {st.Name} (mesh 0x{mesh:X}): {key}");
        }

        /// <summary>The GFD Mesh (model instance) that owns the given bone/node: the nearest ancestor carrying a
        /// Mesh object whose hierarchy contains the node.</summary>
        private static nint FindMeshOf(nint node)
        {
            if (node == 0) return 0;
            nint n = node;
            for (int i = 0; i < 40 && n != 0; i++)
            {
                if (!Gfd.Readable(n, 0x120)) return 0;
                nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                for (int k = 0; obj != 0 && k < 16 && Gfd.Readable(obj, 0x40); k++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                {
                    if (*(int*)obj != 2) continue;
                    nint h = *(nint*)(obj + MESH_HIERARCHY);
                    // the mesh's hierarchy must contain the node we started from
                    nint x = node;
                    for (int j = 0; j < 64 && x != 0; j++, x = Gfd.NodeParent(x))
                        if (x == h) return obj;
                }
                n = Gfd.NodeParent(n);
            }
            return 0;
        }

        /// <summary>Called by the code that is drawing first person (gameplay or scene look-around).</summary>
        private void SetFirstPersonMesh(nint headNode)
        {
            if (headNode != _meshForHead)
            {
                _meshForHead = headNode;
                _meshCached = FindMeshOf(headNode);
                Log(_meshCached != 0
                    ? $"Joker model (mesh 0x{_meshCached:X}, flags 0x{*(uint*)(_meshCached + MESH_FLAGS):X}) - fade bypass active while drawing first person"
                    : "Joker model mesh not found - fade bypass unavailable for this model");
            }
            if (_meshCached != 0 && !Gfd.Readable(_meshCached, 0x40)) _meshCached = 0;
            s_fpMesh = _meshCached;

            if (_meshDrawHook != null && _configuration.DebugLog && _meshCached != 0 && Environment.TickCount64 - _fadeLogTicks > 5000)
            {
                _fadeLogTicks = Environment.TickCount64;
                uint f = *(uint*)(_meshCached + MESH_FLAGS);
                Log($"fade: Joker mesh flags 0x{f:X} (game fade {((f & MESH_FADE) != 0 ? "ON" : "off")}), bypassed draws in last 5 s: {_fadeBypassCount}");
                _fadeBypassCount = 0;
            }
        }
    }
}
