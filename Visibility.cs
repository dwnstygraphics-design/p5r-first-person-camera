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
    /// Owns every change the mod makes to character geometry flags.
    ///
    /// v0.15: the mod no longer stores or writes back "original" flag snapshots. v0.13/v0.14 restored a snapshot of the
    /// flags; when the snapshot happened to be taken while the game itself had Joker faded/hidden (door transitions),
    /// restoring it re-hid jacket/arms/head permanently, and pieces whose flags the game had changed were dropped
    /// without being restored. Each transition lost more pieces.
    ///
    /// Now only the mod's own deltas are recorded and undone:
    ///   - Hidden: set on a head piece only if it was not already hidden; on restore cleared only if the mod set it.
    ///   - Bounding box / sphere: the bits the mod actually cleared are set again on restore.
    ///   - Post-transparency (the game's close-range fade): cleared while drawing, never restored (the game sets it
    ///     again itself when it wants the fade).
    /// Every other bit, including anything the game changes meanwhile, is never touched.
    /// Geometry objects are shared by every instance of the cached model, so pieces are identified by the geometry
    /// object itself (address + vertex/triangle counts), not by the scene node that currently owns them.
    /// </summary>
    internal unsafe class Visibility
    {
        public const uint BOUNDING_BOX = 1 << 3, BOUNDING_SPHERE = 1 << 4, HIDDEN = 1 << 5, POST_TRANSPARENCY = 1 << 17;
        private const uint CULL = BOUNDING_BOX | BOUNDING_SPHERE;
        private const int GEOM_FLAGS = 0x20, GEOM_NUM_VERTICES = 0x34, GEOM_NUM_TRIANGLES = 0x3C;

        private sealed class Entry
        {
            public nint Geom;
            public int NumVertices, NumTriangles;   // identity of the geometry object
            public bool Head;
            public nint ModelRoot;                  // model root it was collected under (for the liveness check)
            public string OwnerName = "";
            public bool WeSetHidden;                // the mod set HIDDEN (it was visible before)
            public uint WeClearedCull;              // culling bits the mod cleared
            public bool Modified => WeSetHidden || WeClearedCull != 0;
        }

        private readonly object _sync = new();   // update thread (field camera hook) and render thread (look-around) both use the registry
        private readonly Dictionary<nint, Entry> _registry = new();

        // v0.16: when a room loads, the game builds Joker's new model as a COPY of the current one (new geometry objects,
        // same meshes). A copy made while first person was drawing inherits the mod's changes (head Hidden, culling bits
        // cleared) as if they were the game's own state, and the copy was never restored -> headless Joker in 3P.
        // Every mesh the mod ever changed is remembered by (vertex count, triangle count) with what was changed, so
        // copies carrying exactly the mod's signature can be recognised and repaired.
        private readonly Dictionary<(int, int), (bool Hid, uint Cull)> _lineage = new();
        private long _lastRepairTicks;
        private nint _lastRepairRoot;
        private readonly List<Entry> _active = new();
        private nint _activeRoot;
        private readonly Action<string> _log;

        public Visibility(Action<string> log) { _log = log; }

        public bool AnyModified { get; private set; }

        /// <summary>Geometry of the head pieces (face, hair, glasses, eyes) of the model first person is attached to;
        /// read by the render thread's draw hook. Immutable snapshot.</summary>
        public volatile nint[] HeadPieces = Array.Empty<nint>();
        private nint[] _headSnapshot = Array.Empty<nint>();

        /// <summary>
        /// Head pieces hidden in first person. Whole name parts only (split at '_', digits and spaces), so outfit
        /// pieces such as a "cape" or "escape" never match "cap", and nothing of the body, hands, clothes, shoes or
        /// carried items (smartphone, bag) is ever hidden. Observed names: c0001_face01_low, c0001_hair_low, meganeD01a.
        /// </summary>
        public static volatile bool KeepFace = true;
        public static volatile bool ClearCulling = false;   // v0.20.17: off (crash, see ApplyLocked)
        private bool _collectedKeepFace = true;
        internal static bool IsHeadMeshName(string n)
        {
            string l = n.ToLowerInvariant();
            if (l.Contains("hair") || l.Contains("megane") || l.Contains("glass")) return true;
            // v0.20.14: the face/neck mesh may stay (camera inside it -> its outside faces are culled; closes the neck)
            if (l.Contains("face")) return !KeepFace || l.Contains("blur");
            foreach (var tok in System.Text.RegularExpressions.Regex.Split(l, "[^a-z]+"))
                if (tok is "head" or "eye" or "eyes" or "hat" or "cap" or "mask" or "kamen" or "hood"
                    or "tan" or "tongue" or "highlight" or "teeth" or "mouth") return true;   // v0.20.12: tongue (tan01), eye highlights
            return false;
        }

        private static bool Same(Entry e)
        {
            if (!Gfd.Readable(e.Geom, 0x48)) return false;
            if (*(int*)e.Geom != 4) return false;   // still a geometry object
            return *(int*)(e.Geom + GEOM_NUM_VERTICES) == e.NumVertices && *(int*)(e.Geom + GEOM_NUM_TRIANGLES) == e.NumTriangles;
        }

        private void Collect(nint root, Func<string, int, bool> isAttachedModel)
        {
            _active.Clear();
            _activeRoot = root;
            if (root == 0 || !Gfd.Readable(root, 0x120)) return;
            int heads = 0;
            Gfd.WalkNodes(root, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (isAttachedModel(name, d)) return Gfd.Walk.SkipChildren;
                nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                for (int i = 0; obj != 0 && i < 16 && Gfd.Readable(obj, 0x48); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                {
                    if (*(int*)obj != 4) continue;
                    bool head = IsHeadMeshName(name);
                    if (!_registry.TryGetValue(obj, out var e) || !Same(e))
                    {
                        e = new Entry { Geom = obj, NumVertices = *(int*)(obj + GEOM_NUM_VERTICES), NumTriangles = *(int*)(obj + GEOM_NUM_TRIANGLES) };
                        // a copy of a mesh the mod changed earlier, still carrying the mod's changes: they are ours to undo
                        if (_lineage.TryGetValue((e.NumVertices, e.NumTriangles), out var lin))
                        {
                            uint fl = *(uint*)(obj + GEOM_FLAGS);
                            if (lin.Hid && (fl & HIDDEN) != 0 && (fl & CULL) == 0) e.WeSetHidden = true;
                            e.WeClearedCull = lin.Cull & ~fl;
                            if (e.Modified) AnyModified = true;
                        }
                        _registry[obj] = e;
                    }
                    e.Head = head; e.OwnerName = name; e.ModelRoot = root;
                    if (!_active.Contains(e)) _active.Add(e);
                    if (head) heads++;
                }
                return Gfd.Walk.Continue;
            }, 4000);
            var hiddenNames = _active.Where(x => x.Head).Select(x => x.OwnerName).Distinct();
            var keptNames = _active.Where(x => !x.Head).Select(x => x.OwnerName).Distinct();
            _headSnapshot = _active.Where(x => x.Head).Select(x => x.Geom).ToArray();
            _log($"Character geometry: {_active.Count} pieces. Hidden in first person: [{string.Join(", ", hiddenNames)}]  visible: [{string.Join(", ", keptNames)}]");
        }

        /// <summary>First person is drawing from inside this character: keep the body drawable, hide the head.</summary>
        public void Apply(nint root, bool keepBody, bool hideHead, Func<string, int, bool> isAttachedModel)
        {
            lock (_sync) ApplyLocked(root, keepBody, hideHead, isAttachedModel);
        }

        private void ApplyLocked(nint root, bool keepBody, bool hideHead, Func<string, int, bool> isAttachedModel)
        {
            if (!keepBody && !hideHead) { RestoreAll(); return; }
            if (root != _activeRoot || _collectedKeepFace != KeepFace) { RestoreAll(); _collectedKeepFace = KeepFace; Collect(root, isAttachedModel); }
            foreach (var e in _active)
            {
                if (!Same(e)) continue;
                uint* f = (uint*)(e.Geom + GEOM_FLAGS);
                uint v = *f;
                if (keepBody)
                {
                    // v0.20.17: the bounding-box / bounding-sphere bits are NO LONGER cleared. Crash in the attic
                    // (P5R.exe+0x5ED4D77, called from the geometry cull update 0x140213580 at 0x140214084): with
                    // bit 3 (bounding box) set, the game multiplies through the piece's per-pass cull object
                    // (geometry + (pass+6)*0x20) without a null check. While the mod had the bit cleared, the game
                    // never set that slot up; when the bit came back on first-person OFF, the slot was still null ->
                    // read of 0x0 two seconds later. Culling stays exactly the game's own.
                    uint cull = ClearCulling ? v & CULL : 0;
                    if (cull != 0) { e.WeClearedCull |= cull; v &= ~CULL; }
                    v &= ~POST_TRANSPARENCY;
                }
                // v0.20.6: the head is no longer hidden here (persistent flag also removed it from the shadow); it is
                // hidden per draw call in Mod.MeshDraw, outside the shadow pass. Only the body/culling part stays here.
                if (hideHead) HeadPieces = _headSnapshot;
                if (v != *f) *f = v;
                if (e.Modified)
                {
                    AnyModified = true;
                    var key = (e.NumVertices, e.NumTriangles);
                    _lineage.TryGetValue(key, out var lin);
                    _lineage[key] = (lin.Hid || e.WeSetHidden, lin.Cull | e.WeClearedCull);
                }
            }
        }

        /// <summary>
        /// Repairs copies of Joker's model the mod never saw (built by the game during a room change while first person
        /// was active) that still carry the mod's signature. Only called while first person is NOT drawing.
        /// The signature (Hidden set AND both culling bits missing) is never produced by the game itself on these meshes,
        /// whose original flags always have the culling bits, so a head the game hides on purpose is left alone.
        /// </summary>
        public void RepairCopies(nint root, bool force = false)
        {
            lock (_sync) RepairCopiesLocked(root, force);
        }

        private void RepairCopiesLocked(nint root, bool force = false)
        {
            if (_lineage.Count == 0 || root == 0) return;
            long now = Environment.TickCount64;
            if (!force && root == _lastRepairRoot && now - _lastRepairTicks < 750) return;
            _lastRepairTicks = now; _lastRepairRoot = root;
            int repaired = 0;
            {
                Gfd.WalkNodes(root, (n, d) =>
                {
                    nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                    for (int i = 0; obj != 0 && i < 16 && Gfd.Readable(obj, 0x48); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                    {
                        if (*(int*)obj != 4) continue;
                        if (!_lineage.TryGetValue((*(int*)(obj + GEOM_NUM_VERTICES), *(int*)(obj + GEOM_NUM_TRIANGLES)), out var lin)) continue;
                        uint* f = (uint*)(obj + GEOM_FLAGS);
                        uint v = *f, nv = v;
                        if (lin.Hid && (v & HIDDEN) != 0 && (v & CULL) == 0) nv &= ~HIDDEN;
                        if ((nv & CULL) == 0 && lin.Cull != 0) nv |= lin.Cull;
                        if (nv != v) { *f = nv; repaired++; }
                    }
                    return Gfd.Walk.Continue;
                }, 3000);
            }
            if (repaired > 0) _log($"Repaired {repaired} copied model pieces that still carried first-person changes");
        }

        /// <summary>Undoes exactly the mod's own changes on every piece that still exists. Cheap when nothing is modified.</summary>
        public void RestoreAll()
        {
            lock (_sync) RestoreAllLocked();
        }

        private void RestoreAllLocked()
        {
            _activeRoot = 0;
            _active.Clear();
            if (!AnyModified) return;
            int restored = 0, gone = 0;
            // v0.18.5 crash fix: only write to pieces of a model that is provably still part of the live scene.
            // When the Mementos car takes over, the game frees Joker's field model; its memory stays mapped and still
            // looks valid (object id, vertex/triangle counts), so the restore wrote into blocks the allocator had already
            // reclaimed: heap corruption, crash a moment later, no access violation. Freed models are skipped; copies
            // the game makes later are still repaired by the lineage check.
            var liveByRoot = new Dictionary<nint, HashSet<nint>?>();
            foreach (var e in _registry.Values)
            {
                if (!e.Modified) continue;
                if (!liveByRoot.TryGetValue(e.ModelRoot, out var live)) liveByRoot[e.ModelRoot] = live = LiveGeometry(e.ModelRoot);
                if (live != null && live.Contains(e.Geom) && Same(e))
                {
                    uint* f = (uint*)(e.Geom + GEOM_FLAGS);
                    uint v = *f;
                    if (e.WeSetHidden) v &= ~HIDDEN;
                    v |= e.WeClearedCull;
                    *f = v;
                    restored++;
                }
                else gone++;
                e.WeSetHidden = false; e.WeClearedCull = 0;
            }
            AnyModified = false;
            // forget everything that is not part of a live model any more
            foreach (var k in _registry.Where(kv => !(liveByRoot.TryGetValue(kv.Value.ModelRoot, out var l) && l != null && l.Contains(kv.Key)))
                                       .Select(kv => kv.Key).ToList())
                _registry.Remove(k);
            _log($"Character visibility restored ({restored} pieces{(gone > 0 ? $", {gone} skipped: model already unloaded" : "")})");
        }

        /// <summary>
        /// Geometry objects of a model, but only if the model is provably still part of the live scene: its top node
        /// must be in the child list of a current scene root, and the model root must be reachable downwards from there.
        /// Every pointer followed comes from live nodes, so a freed model (whose stale memory still looks intact) is never
        /// accepted. Returns null if the model is not live.
        /// </summary>
        private static HashSet<nint>? LiveGeometry(nint modelRoot)
        {
            if (modelRoot == 0 || !Gfd.NodeOk(modelRoot)) return null;
            foreach (nint sceneRoot in Gfd.SceneRoots())
            {
                if (sceneRoot == 0 || !Gfd.NodeOk(sceneRoot)) continue;
                // candidate top: ancestor of modelRoot directly under this scene root (computed from possibly stale data...)
                nint top = modelRoot;
                for (int i = 0; i < 64 && top != 0; i++) { nint p = Gfd.NodeParent(top); if (p == sceneRoot) break; top = p; }
                if (top == 0) continue;
                // ...then proven from live data: top is in the scene root's child list
                bool listed = false;
                nint c = Gfd.NodeOk(sceneRoot) ? *(nint*)(sceneRoot + Gfd.NODE_CHILD) : 0;
                for (int i = 0; c != 0 && i < 8192 && Gfd.NodeOk(c); i++, c = *(nint*)(c + Gfd.NODE_NEXT))
                    if (c == top) { listed = true; break; }
                if (!listed) continue;
                // and the model root is reachable downwards from top
                bool reached = top == modelRoot;
                if (!reached)
                    Gfd.WalkNodes(top, (n, d) => { if (n == modelRoot) { reached = true; return Gfd.Walk.Stop; } return Gfd.Walk.Continue; }, 8000);
                if (!reached) continue;
                var set = new HashSet<nint>();
                Gfd.WalkNodes(modelRoot, (n, d) =>
                {
                    nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                    for (int i = 0; obj != 0 && i < 16 && Gfd.Readable(obj, 0x48); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                        if (*(int*)obj == 4) set.Add(obj);
                    return Gfd.Walk.Continue;
                }, 4000);
                return set;
            }
            return null;
        }
    }
}
