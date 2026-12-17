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

using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Reloaded.Memory.SigScan.ReloadedII.Interfaces;
using Reloaded.Mod.Interfaces;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// Minimal read/write access to Persona 5 Royal's GFD engine structures.
    /// Offsets were derived from rirurin's opengfd / xrd744-lib (the libraries the Freecam mod is built on).
    /// </summary>
    internal static unsafe class Gfd
    {
        // ---- gfdGlobal (Steam) ----
        public const int GLOBAL_GRAPHICS = 0x30;
        public const int GRAPHICS_SCENE_ARRAY = 0x30;           // [*mut Scene; 2]
        public const int GRAPHICS_FRAME_ID = 0xB74;              // u32, index of current scene
        public const int GLOBAL_TASKS = 0x2C40;                  // TaskGlobal
        public const int TASKGLOBAL_BEGIN = 0x08;                // TaskList { head, tail }
        public const int TASKGLOBAL_UPDATE = 0x18;               // TaskList { head, tail }

        // ---- gfdTask ----
        public const int TASK_NAME = 0x10;                       // gfdName { flags, pad, *str, len, hash }
        public const int TASK_UPDATE_FN = 0x30;
        public const int TASK_MAIN_WORK = 0x48;
        public const int TASK_IDLE_PREV = 0x70;
        public const int TASK_UPDATE_PREV = 0x80;

        // ---- gfdScene ----
        public const int SCENE_CAMERA = 0x10;

        // ---- gfdCamera ----
        public const int CAMERA_VIEW = 0x20;                     // Mat4 (column major / glam)
        public const int CAMERA_NEAR = 0x1A0;
        public const int CAMERA_FAR = 0x1A4;
        public const int CAMERA_FOVY = 0x1A8;
        public const int CAMERA_ROLL = 0x1B0;
        public const int CAMERA_DIRTY = 0x1B4;

        // ---- gfdNode ----
        public const int OBJECT_PARENT = 0x08;                   // gfdObject.parent (Node*)
        public const int NODE_WORLD_TM = 0x20;                   // Mat4, translation at +0x30 of matrix
        public const int NODE_CHILD = 0xD8;
        public const int NODE_NEXT = 0xE0;
        public const int NODE_NAME = 0xF0;
        public const int NODE_VISIBILITY = 0x108;

        // ---- fld::Camera ("field camera CTRL" task work) ----
        public const int FLDCAM_FLAG = 0x0C;
        public const int FLDCAM_MODE = 0x10;
        public const int FLDCAM_GFD_CAMERA = 0x50;
        public const int FLDCAM_TARGET_NODE = 0x58;
        public const int FLDCAM_TARGET_OFFSET = 0x60;
        public const int FLDCAM_TARGET_POS = 0x80;
        public const int FLDCAM_TARGET_POS_REAL = 0xA0;
        public const int FLDCAM_EYE = 0xC0;
        public const int FLDCAM_LOOKAT = 0xD0;
        public const int FLDCAM_DISTANCE = 0x130;
        public const int FLDCAM_LOCK_REF = 0x268;
        public const uint FLDCAM_FLAG_CAMERA_LOCKED = 1 << 2;

        private static delegate* unmanaged<nint> _getGlobalExport;
        private static delegate* unmanaged<nint> _getPadExport;
        private static nint _globalFallback;

        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern nint GetModuleHandleA(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern nint GetProcAddress(nint module, string name);

        public static void Init(IStartupScanner? scanner)
        {
            TryBindOpenGfd();
            if (scanner == null) return;
            // Fallback: resolve gfdGlobal ourselves (same signature opengfd uses).
            var baseAddr = Process.GetCurrentProcess().MainModule!.BaseAddress;
            scanner.AddMainModuleScan("F7 05 ?? ?? ?? ?? 00 00 00 02", res =>
            {
                if (!res.Found) { FileLog.Write("gfdGlobal signature not found"); return; }
                nint ins = baseAddr + res.Offset;
                int disp = *(int*)(ins + 2);
                _globalFallback = ins + 6 + disp - 44;
                FileLog.Write($"gfdGlobal (own scan): 0x{_globalFallback:X}");
            });
        }

        private static void TryBindOpenGfd()
        {
            if (_getGlobalExport != null) return;
            var mod = GetModuleHandleA("opengfd_globals.dll");
            if (mod == 0) return;
            var g = GetProcAddress(mod, "get_gfd_global");
            var p = GetProcAddress(mod, "get_pad_instance");
            if (g != 0) _getGlobalExport = (delegate* unmanaged<nint>)g;
            if (p != 0) _getPadExport = (delegate* unmanaged<nint>)p;
            FileLog.Write($"Bound to opengfd_globals.dll (global: {g != 0}, pad: {p != 0})");
        }

        public static nint Global
        {
            get
            {
                if (_getGlobalExport != null)
                {
                    var v = _getGlobalExport();
                    if (v != 0) return v;
                }
                return _globalFallback;
            }
        }

        /// <summary>Returns the game's own pad state (ControllerPlatform[0]) captured by opengfd, or 0.</summary>
        public static nint PadState => _getPadExport != null ? _getPadExport() : 0;

        public static void LateBind() => TryBindOpenGfd();

        public static bool NameEquals(nint pName, string name)
        {
            if (!Readable(pName, 0x14)) return false;
            nint str = *(nint*)(pName + 0x8);
            int len = *(int*)(pName + 0x10);
            if (str == 0 || len != name.Length || !Readable(str, len)) return false;
            byte* s = (byte*)str;
            for (int i = 0; i < len; i++)
                if (s[i] != (byte)name[i]) return false;
            return true;
        }

        public static string ReadName(nint pName)
        {
            if (!Readable(pName, 0x14)) return "";
            nint str = *(nint*)(pName + 0x8);
            int len = *(int*)(pName + 0x10);
            if (str == 0 || len <= 0 || len > 256 || !Readable(str, len)) return "";
            return Marshal.PtrToStringAnsi(str, len);
        }

        /// <summary>Equivalent of opengfd's Task::find_by_str (update list, then begin list).</summary>
        public static nint FindTask(string name)
        {
            nint glb = Global;
            if (glb == 0) return 0;
            nint tasks = glb + GLOBAL_TASKS;
            int guard = 0;
            // tasks are created and destroyed all the time: every link is validated before it is followed
            if (!Readable(tasks + TASKGLOBAL_BEGIN + 8, 8) || !Readable(tasks + TASKGLOBAL_UPDATE + 8, 8)) return 0;
            for (nint t = *(nint*)(tasks + TASKGLOBAL_UPDATE + 8); t != 0 && guard < 8192 && Readable(t, 0x90); t = *(nint*)(t + TASK_UPDATE_PREV), guard++)
                if (NameEquals(t + TASK_NAME, name)) return t;
            guard = 0;
            for (nint t = *(nint*)(tasks + TASKGLOBAL_BEGIN + 8); t != 0 && guard < 8192 && Readable(t, 0x90); t = *(nint*)(t + TASK_IDLE_PREV), guard++)
                if (NameEquals(t + TASK_NAME, name)) return t;
            return 0;
        }

        public static nint CurrentSceneCamera()
        {
            nint glb = Global;
            if (glb == 0) return 0;
            uint id = *(uint*)(glb + GLOBAL_GRAPHICS + GRAPHICS_FRAME_ID);
            if (id > 1) return 0;
            nint scene = *(nint*)(glb + GLOBAL_GRAPHICS + GRAPHICS_SCENE_ARRAY + (int)id * 8);
            if (scene == 0 || !Readable(scene + SCENE_CAMERA, 8)) return 0;
            return *(nint*)(scene + SCENE_CAMERA);
        }

        public static Matrix4x4 ReadView(nint cam) => Readable(cam + CAMERA_VIEW, 64) ? *(Matrix4x4*)(cam + CAMERA_VIEW) : Matrix4x4.Identity;
        public static void WriteView(nint cam, in Matrix4x4 view) { if (Readable(cam + CAMERA_VIEW, 64)) *(Matrix4x4*)(cam + CAMERA_VIEW) = view; }

        /// <summary>Validated reads for diagnostics: a stale address gives the default value instead of a crash.</summary>
        public static T Safe<T>(nint p) where T : unmanaged => Readable(p, sizeof(T)) ? *(T*)p : default;

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION
        {
            public nint BaseAddress, AllocationBase; public uint AllocationProtect; public nint RegionSize;
            public uint State, Protect, Type;
        }
        [DllImport("kernel32")] private static extern nint VirtualQuery(nint addr, out MEMORY_BASIC_INFORMATION mbi, nint len);

        /// <summary>
        /// True if [p, p+size) is committed, readable memory (guards against stale pointers after map changes).
        /// v0.18: every pointer the mod follows in the scene graph goes through this. P5R updates and streams its scene
        /// graph partly on worker threads; following a node that is being freed led into unmapped memory and crashed the
        /// game (v0.16 whole-scene repair scan, v0.17 NPC diagnostic in Mementos). Regions are cached per thread for
        /// 100 ms, so the check costs a few comparisons instead of a system call.
        /// </summary>
        public static bool Readable(nint p, int size)
        {
            if (p < 0x10000 || p > 0x7FFFFFFFFFFF || size < 0) return false;
            nint end = p + size;
            long now = Environment.TickCount64;
            var cache = t_regions ??= new (nint, nint, long)[32];
            for (int i = 0; i < cache.Length; i++)
            {
                var (b, e, t) = cache[i];
                if (p >= b && end <= e && now - t < 100) return true;
            }
            return ReadableSlow(p, size, now, 0);
        }

        [ThreadStatic] private static (nint, nint, long)[]? t_regions;
        [ThreadStatic] private static int t_next;

        private static bool ReadableSlow(nint p, int size, long now, int depth)
        {
            if (depth > 4) return false;
            if (VirtualQuery(p, out var mbi, sizeof(MEMORY_BASIC_INFORMATION)) == 0) return false;
            if (mbi.State != 0x1000) return false;
            const uint ok = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            if ((mbi.Protect & ok) == 0 || (mbi.Protect & 0x100) != 0) return false;
            nint end = mbi.BaseAddress + mbi.RegionSize;
            var cache = t_regions ??= new (nint, nint, long)[32];
            cache[t_next] = (mbi.BaseAddress, end, now);
            t_next = (t_next + 1) % cache.Length;
            return p + size <= end || ReadableSlow(end, (int)(p + size - end), now, depth + 1);
        }

        public const int SCENE_HIERARCHY = 0x50;
        public const int SCENE_VIEW_CB = 0x1A0;
        public const int SCENE_VIEW_CB_DATA = 0x1A8;

        /// <summary>Hierarchy root nodes of both GFD scene slots (0 if unavailable).</summary>
        public static nint[] SceneRoots()
        {
            var r = new nint[2];
            for (int i = 0; i < 2; i++)
            {
                nint sc = Scene(i);
                if (sc != 0 && Readable(sc + SCENE_HIERARCHY, 8)) r[i] = *(nint*)(sc + SCENE_HIERARCHY);
            }
            return r;
        }

        public static nint Scene(int index)
        {
            nint glb = Global;
            if (glb == 0) return 0;
            return *(nint*)(glb + GLOBAL_GRAPHICS + GRAPHICS_SCENE_ARRAY + index * 8);
        }

        public const int NODE_SIZE = 0x120;
        public static bool NodeOk(nint node) => Readable(node, NODE_SIZE);
        public static Vector3 NodeWorldPos(nint node) => NodeOk(node) ? ReadVec3(node + NODE_WORLD_TM + 0x30) : Vector3.Zero;
        public static Matrix4x4 NodeWorld(nint node) => NodeOk(node) ? *(Matrix4x4*)(node + NODE_WORLD_TM) : Matrix4x4.Identity;
        public static nint NodeParent(nint node) => Readable(node + OBJECT_PARENT, 8) ? *(nint*)(node + OBJECT_PARENT) : 0;
        public static string NodeName(nint node) => NodeOk(node) ? ReadName(node + NODE_NAME) : "";

        public const int NODE_OBJECT_HEAD = 0x110;
        public const int OBJECT_NEXT = 0x18;

        /// <summary>Visit result: continue, skip this node's children, or stop.</summary>
        public enum Walk { Continue, SkipChildren, Stop }

        /// <summary>Depth-first walk over a node subtree (bounded).</summary>
        public static void WalkNodes(nint root, Func<nint, int, Walk> visit, int maxNodes = 4096)
        {
            var stack = new Stack<(nint, int)>();
            stack.Push((root, 0));
            int count = 0;
            while (stack.Count > 0 && count++ < maxNodes)
            {
                var (n, depth) = stack.Pop();
                if (n == 0 || !NodeOk(n)) continue;   // stale/freed node: do not follow it
                var r = visit(n, depth);
                if (r == Walk.Stop) return;
                nint next = *(nint*)(n + NODE_NEXT);
                if (next != 0 && depth > 0) stack.Push((next, depth));
                if (r == Walk.SkipChildren) continue;
                nint child = *(nint*)(n + NODE_CHILD);
                if (child != 0 && depth < 64) stack.Push((child, depth + 1));
            }
        }

        public static string Hex(nint p, int len)
        {
            // v0.20.1 crash fix: the R3 debug dump read up to 2 KB from saved addresses that are freed/unmapped in scenes
            if (!Readable(p, len)) return $" (0x{p:X}: not readable)";
            var sb = new System.Text.StringBuilder(len * 3);
            byte* b = (byte*)p;
            for (int i = 0; i < len; i++)
            {
                if (i % 32 == 0) sb.Append($"\n      +{i:X3}: ");
                sb.Append(b[i].ToString("X2"));
                if (i % 4 == 3) sb.Append(' ');
            }
            return sb.ToString();
        }

        public static Vector3 ReadVec3(nint p) => new(*(float*)p, *(float*)(p + 4), *(float*)(p + 8));

        public static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }
}
