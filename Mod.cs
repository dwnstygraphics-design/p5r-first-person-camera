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
using p5rpc.firstpersoncamera.Configuration;
using p5rpc.firstpersoncamera.Template;
using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;
using Reloaded.Memory.SigScan.ReloadedII.Interfaces;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// First person camera for Persona 5 Royal.
    ///
    ///  * The game's field camera ("field camera CTRL") keeps running in the background, but before each of its
    ///    updates we give it back its own previous view matrix, so overriding the view never confuses it.
    ///  * The mod owns the view direction (yaw + pitch) while in first person; the right stick is taken away from the game.
    ///    in gfdDevicePadGetData: the right stick is consumed by the mod, and the left stick is rotated so the
    ///    game's camera-relative movement goes where the first-person view is looking.
    ///  * The camera is attached to the controlled character's head bone.
    ///  * Events/cutscenes and scripted camera locks blend back to the normal camera.
    /// </summary>
    public unsafe partial class Mod : ModBase
    {
        private readonly IReloadedHooks? _hooks;
        private Config _configuration;

        // ---- hooks ----
        [Function(CallingConventions.Microsoft)]
        public delegate void FldPCMoveUpdateFn(nint task, float delta);
        [Function(CallingConventions.Microsoft)]
        public delegate ulong TaskUpdateFn(nint task, float delta);
        [Function(CallingConventions.Microsoft)]
        public delegate byte PadGetDataFn(uint id, nint result, nint a3);
        [Function(CallingConventions.Microsoft)]
        public delegate uint XInputGetStateFn(uint index, nint state);

        private IHook<FldPCMoveUpdateFn>? _pcMoveHook;
        private IHook<TaskUpdateFn>? _evtLoopHook;
        private IHook<TaskUpdateFn>? _fldCamHook;
        private IHook<PadGetDataFn>? _padHook;
        private IHook<XInputGetStateFn>? _xinputHook;
        private int _xiRemapFrame = -1000;

        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
        private static extern nint GetModuleHandleA(string name);
        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
        private static extern nint GetProcAddress(nint module, string name);
        private bool _searchedFldCam;
        private int _fldCamSearchCooldown;

        // ---- state ----
        private bool _wantFirstPerson;
        private float _blend;                       // 0 = third person, 1 = first person
        private bool _controlActive;                // mod currently owns the sticks
        private Vector3 _fwd = -Vector3.UnitZ;      // first person horizontal forward
        private float _pitch;                       // radians, + = up
        private bool _needFacingInit;
        private int _frame;
        private int _lastEventFrame = -1000;
        private int _lastPcMoveFrame = -1000;
        private bool _prevPadToggle, _prevKeyToggle;
        private bool _autoStartDone;
        private readonly EyeStabilizer _stabGameplay = new(), _stabLook = new();
        private bool _haveSmoothed;
        private nint _nearCam;
        private float _savedNear = -1;
        private int _diagCounter;

        // the game's own (third person) camera
        private Matrix4x4 _view3p;
        private bool _have3p;
        private nint _overrodeCam;
        private Matrix4x4 _fpView;
        private long _fpViewTicks = -100000;
        private Vector3 _f3 = -Vector3.UnitZ, _r3 = Vector3.UnitX; // flat basis the game's movement is relative to

        // right stick as read through the game's pad function (-1..1, up = +)
        private float _padRX, _padRY;
        private int _padFrame = -1000;

        // character / head
        private nint _targetNode, _headNode, _modelRoot, _eyeL, _eyeR;
        private string _headName = "";
        private int _headSearchCooldown;
        private int _meshDumpCountdown = -1;

        // input trace (debug)
        private short _trRawLX, _trRawLY, _trOutLX, _trOutLY;
        private int _trPadLX = -1, _trPadLY = -1;
        private Vector3 _lastCharPos;
        private int _traceCounter;

        // own character geometry (fade / cull / head hiding)
        private readonly Visibility _visibility = new(s => FileLog.Write(s));

        // mouse
        private Input.POINT _lastMouse;
        private bool _haveMouse;

        public Mod(ModContext context)
        {
            _hooks = context.Hooks;
            _configuration = context.Configuration;
            s_instance = this;
            FileLog.Init(context.Logger, context.ModLoader.GetDirectoryForModId(context.ModConfig.ModId));
            CrashLog.Install(msg => FileLog.Write(msg));

            IStartupScanner? scanner = null;
            context.ModLoader.GetController<IStartupScanner>()?.TryGetTarget(out scanner);
            Gfd.Init(scanner);

            if (_hooks == null || scanner == null)
            {
                Log("Reloaded hooks or sigscan library unavailable - mod disabled.");
                return;
            }

            var baseAddr = Process.GetCurrentProcess().MainModule!.BaseAddress;
            _gameBase = baseAddr;
            InitUi2D(scanner, baseAddr);
                InitPrim2D(baseAddr);
                InitBattleUi();
            if (_configuration.DebugLog) StartArFixProbe(baseAddr);

            scanner.AddMainModuleScan("40 53 48 83 EC 50 48 8B 59 ?? 0F 29 74 24 ?? 0F 28 F1", res =>
            {
                if (!res.Found) { Log("fldPCMoveUpdate not found!"); return; }
                _pcMoveHook = _hooks.CreateHook<FldPCMoveUpdateFn>(FldPCMoveUpdate, baseAddr + res.Offset).Activate();
                Log($"Hooked fldPCMoveUpdate @ 0x{baseAddr + res.Offset:X}");
            });

            scanner.AddMainModuleScan("48 89 4C 24 ?? 53 56 57 41 54 48 81 EC A8 0C 00 00", res =>
            {
                if (!res.Found) { Log("EvtStateLoop not found (cutscene detection limited)"); return; }
                _evtLoopHook = _hooks.CreateHook<TaskUpdateFn>(EvtStateLoop, baseAddr + res.Offset).Activate();
                Log($"Hooked EvtStateLoop @ 0x{baseAddr + res.Offset:X}");
            });

            HookXInput();
            HookCursor();

            // call site inside a player turning state: lea rdx,[rbp-29h]; mov rcx,r14; call SetCharaRotation; or [r14+298h],rdi
            scanner.AddMainModuleScan("48 8D 55 D7 49 8B CE E8 ?? ?? ?? ?? 49 09 BE 98 02 00 00", res =>
            {
                if (!res.Found) { Log("Character rotation setter not found - body turning disabled"); return; }
                nint call = baseAddr + res.Offset + 7;
                nint target = call + 5 + *(int*)(call + 1);
                _setCharaRotation = (delegate* unmanaged<nint, Quaternion*, void>)target;
                Log($"Character rotation setter @ 0x{target:X}");
            });

            // gfdDevicePadGetData (DirectInput + XInput). Result: u16 buttons, u16 RX, RY, LX, LY (0..255, Y down = +)
            scanner.AddMainModuleScan("40 53 57 41 54 41 55 41 57", res =>
            {
                if (!res.Found) { Log("gfdDevicePadGetData not found - stick remapping disabled"); return; }
                _padHook = _hooks.CreateHook<PadGetDataFn>(PadGetData, baseAddr + res.Offset).Activate();
                Log($"Hooked gfdDevicePadGetData @ 0x{baseAddr + res.Offset:X}");
            });
            InstallMeshDrawHook(scanner, baseAddr);
            InstallBattleHook(scanner, baseAddr);
            InstallFadeTrace(scanner, baseAddr);
        }

        // ------------------------------------------------------------------ hooks

        private nint _pcWork, _fldWork;
        private nint _gameBase;

        // Game function: set field character rotation (fld chara object = pcWork + 0x2670, quaternion x,y,z,w).
        // Used by all player turning states (they build a yaw quaternion, then call this and set +0x298 |= 1<<32).
        private delegate* unmanaged<nint, Quaternion*, void> _setCharaRotation;
        private const int PC_CHARA = 0x2670;            // fld chara object inside the player work
        private const int CHARA_ROTATION = 0x3D0;       // current rotation quaternion (read by movement code)
        private const int CHARA_DIRTY = 0x298;
        private int _bodySetCount;
        private float _lastDt = 1f / 60f;

        private void FldPCMoveUpdate(nint task, float delta)
        {
            _pcWork = *(nint*)(task + Gfd.TASK_MAIN_WORK);
            bool fp = _controlActive && _blend > 0.5f && _configuration.TurnBodyWithCamera && _setCharaRotation != null;
            bool moving = false;
            if (fp)
            {
                try { moving = PreMove(); } catch (Exception e) { Log("PreMove error: " + e.Message); }
            }
            // v0.20.19: Mementos car - backwards input reverses the car instead of turning it around (same method as
            // walking backwards: face the movement direction for the game's movement update, then turn back)
            bool carRev = false; float carYawBefore = 0;
            if (false && !fp && _state == CamState.Vehicle && _blend > 0.5f && _setCharaRotation != null)   // v0.20.21: off - the car keeps its own heading (log: "the game replaced our rotation")
            {
                try { carRev = CarPreMove(out carYawBefore); } catch (Exception e) { Log("CarPreMove error: " + e.Message); }
            }
            _pcMoveHook!.OriginalFunction(task, delta);
            if (fp)
            {
                try { PostMove(moving); } catch (Exception e) { Log("PostMove error: " + e.Message); }
            }
            if (carRev)
            {
                try
                {
                    if (CarReady(out nint cc))
                    {
                        if (_carRevLogs < 4)
                        {
                            _carRevLogs++;
                            float after = RawYaw(cc);
                            Log($"[car reverse] yaw before {carYawBefore * 57.3f:F0}, set {_carRevSet * 57.3f:F0}, after the game's update {after * 57.3f:F0} " +
                                $"(the game {(MathF.Abs(MathF.IEEERemainder(after - _carRevSet, 2 * MathF.PI)) < 0.3f ? "kept" : "replaced")} our rotation)");
                        }
                        SetRawYaw(cc, carYawBefore);
                    }
                }
                catch (Exception e) { Log("CarPostMove error: " + e.Message); }
            }
            if (_state == CamState.Vehicle && _configuration.DebugLog) { try { CarYawScan(); } catch { } }
            // the movement update has read the first-person view: give the camera its own view back immediately
            try
            {
                nint oc = _overrodeCam;
                if (oc != 0 && _have3p && Gfd.Readable(oc + Gfd.CAMERA_VIEW, 64)) { Gfd.WriteView(oc, _view3p); _overrodeCam = 0; }
            }
            catch { }
            _lastPcMoveFrame = _frame;
            _lastPcMoveTicks = Environment.TickCount64;
            if (_fldCamHook == null) TryHookFieldCamera();
        }

        private ulong EvtStateLoop(nint task, float delta)
        {
            _lastEventFrame = _frame;
            _lastEventTicks = Environment.TickCount64;
            try { EnsureViewCallback(); } catch { }
            return _evtLoopHook!.OriginalFunction(task, delta);
        }

        private byte PadGetData(uint id, nint result, nint a3)
        {
            byte ok = _padHook!.OriginalFunction(id, result, a3);
            if (ok == 0 || result == 0) return ok;
            try { ProcessPad(result); }
            catch (Exception e) { Log("Pad error: " + e.Message); }
            return ok;
        }

        // ---- v0.20.29: cursor warps ----
        // P5R moves the mouse cursor itself when a conversation opens / closes (dialogue UI). With mouse look reading
        // cursor movement, that warp turned the view up/down at every conversation (v0.18.3 therefore switched mouse
        // look off outside player control - mouse+keyboard players could not look around in dialogue). Now every
        // SetCursorPos call of the game resets the mouse reference, so a warp is never read as movement, and mouse
        // look stays available in conversations.
        [Function(CallingConventions.Microsoft)]
        public delegate int SetCursorPosFn(int x, int y);
        private IHook<SetCursorPosFn>? _setCursorHook;
        private static volatile bool s_cursorWarped;
        private static long s_cursorWarpTicks;
        // v0.20.32: the mouse movement made up to each warp is kept (the game re-centres the cursor while the player
        // moves; dropping the reference on every warp made the mouse dead while WASD was held)
        private static readonly object s_mouseLock = new();
        private static bool s_mRefValid; private static int s_mRefX, s_mRefY; private static float s_mAccX, s_mAccY;
        private static int s_warpCount;
        private long _mouseDiagTicks; private float _mouseSumX; private int _inControlFlips;
        private int SetCursorPosImpl(int x, int y)
        {
            try
            {
                if (Input.GetCursor(out var pre))
                    lock (s_mouseLock)
                    {
                        if (s_mRefValid) { s_mAccX += pre.X - s_mRefX; s_mAccY += pre.Y - s_mRefY; }
                        s_mRefX = x; s_mRefY = y; s_mRefValid = true;
                    }
                s_warpCount++;
            }
            catch { }
            s_cursorWarpTicks = Environment.TickCount64;
            return _setCursorHook!.OriginalFunction(x, y);
        }
        private void HookCursor()
        {
            nint mod = GetModuleHandleA("user32.dll");
            nint fn = mod != 0 ? GetProcAddress(mod, "SetCursorPos") : 0;
            if (fn == 0) { Log("SetCursorPos not found - cursor warps not filtered"); return; }
            _setCursorHook = _hooks!.CreateHook<SetCursorPosFn>(SetCursorPosImpl, fn).Activate();
            Log($"Hooked user32!SetCursorPos @ 0x{fn:X} (cursor warps are not read as mouse look)");
        }

        private void HookXInput()
        {
            foreach (var dll in new[] { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" })
            {
                nint mod = GetModuleHandleA(dll);
                if (mod == 0) continue;
                nint fn = GetProcAddress(mod, "XInputGetState");
                if (fn == 0) continue;
                _xinputHook = _hooks!.CreateHook<XInputGetStateFn>(XInputGetStateImpl, fn).Activate();
                Input.OriginalGetState = (delegate* unmanaged[Stdcall]<uint, Input.XINPUT_STATE*, uint>)_xinputHook.OriginalFunctionAddress;
                Log($"Hooked {dll}!XInputGetState @ 0x{fn:X}");
                return;
            }
            Log("XInput not loaded yet - XInput stick remapping unavailable");
        }

        /// <summary>
        /// The game reads the controller through XInputGetState. While first person is active the right stick is
        /// removed (the mod uses it to look around). Optional legacy mode: the left stick is rotated from view space into the game's
        /// camera space, so "forward" walks where you are looking.
        /// </summary>
        private uint XInputGetStateImpl(uint index, nint state)
        {
            uint r = _xinputHook!.OriginalFunction(index, state);
            if (index == 0) { try { EnsureViewCallback(); } catch { } }
            if (r != 0 || state == 0) return r;
            if ((_state == CamState.SceneLook || _state == CamState.Battle || (_state == CamState.Vehicle && _blend > 0f)) && !_controlActive)
            {
                // look-only scenes: the right stick looks around, the game does not get it (left stick untouched: menus/choices)
                // v0.20.13: in the car the game's own chase camera is the look direction -> right stick goes to the game
                var lp = (Input.XINPUT_GAMEPAD*)(state + 4);
                lp->sThumbRX = 0; lp->sThumbRY = 0;
                if (CarSteerActive())
                {
                    float lx = lp->sThumbLX / 32767f, ly = lp->sThumbLY / 32767f;
                    CarSteer(lx, ly, out float sx, out float sy);
                    lp->sThumbLX = (short)Math.Clamp((int)MathF.Round(sx * 32767f), -32767, 32767);
                    lp->sThumbLY = (short)Math.Clamp((int)MathF.Round(sy * 32767f), -32767, 32767);
                    _xiRemapFrame = _frame;
                }
                return r;
            }
            if (!_controlActive || _configuration.UseGameCameraRotation) return r;
            try
            {
                var gp = (Input.XINPUT_GAMEPAD*)(state + 4);
                gp->sThumbRX = 0;
                gp->sThumbRY = 0;
                _trRawLX = gp->sThumbLX; _trRawLY = gp->sThumbLY;
                float lx = gp->sThumbLX / 32767f, ly = gp->sThumbLY / 32767f;
                if (_configuration.RotateMovementInput && lx * lx + ly * ly > 0.0004f)
                {
                    RotateStick(lx, ly, out float sx, out float sy);
                    gp->sThumbLX = (short)Math.Clamp((int)MathF.Round(sx * 32767f), -32767, 32767);
                    gp->sThumbLY = (short)Math.Clamp((int)MathF.Round(sy * 32767f), -32767, 32767);
                }
                _trOutLX = gp->sThumbLX; _trOutLY = gp->sThumbLY;
                _xiRemapFrame = _frame;
            }
            catch { }
            return r;
        }

        /// <summary>v0.20.21: first-person car steering is active.</summary>
        private bool CarSteerActive() => _state == CamState.Vehicle && _blend > 0.5f && _vehFront != 0 && _configuration.CarReverse;

        /// <summary>
        /// v0.20.21: the car steers toward the stick direction relative to the game's chase camera and always drives
        /// along its own heading (the log showed it rebuilds its rotation from its own state every update, so it
        /// cannot be pointed backwards). In first person the stick is taken relative to the CAR instead:
        /// forward = straight on, left/right = steer (at most CarSteerAngle off the heading, so holding A/D keeps
        /// turning like a steering wheel), back = brake (no input -> the car stops instead of turning around).
        /// The result is converted into the chase camera's space, which is what the game expects.
        /// </summary>
        private void CarSteer(float lx, float ly, out float sx, out float sy)
        {
            sx = 0; sy = 0;
            if (!VehicleForward(out Vector3 carFwd)) { sx = lx; sy = ly; return; }
            float mag = MathF.Min(1f, MathF.Sqrt(lx * lx + ly * ly));
            if (mag < 0.05f) return;
            if (ly < -0.2f && MathF.Abs(lx) < 0.5f) return;                    // pulling back: brake / stop
            // v0.20.25: the v0.20.21 steering (the version the user confirmed as the best-working one)
            float maxA = Math.Clamp(_configuration.CarSteerAngle, 10f, 90f) * MathF.PI / 180f;
            float a = MathF.Atan2(lx, MathF.Max(ly, 0f));                       // 0 = straight on, +-90 = full side
            a = Math.Clamp(a, -maxA, maxA);
            _steerDiagIn = a / maxA;
            Vector3 w = RotateYaw(carFwd, a) * mag;
            sx = Vector3.Dot(w, _r3);
            sy = Vector3.Dot(w, _f3);
        }

        /// <summary>Converts a stick vector in first-person view space into the game's camera space.</summary>
        private void RotateStick(float lx, float ly, out float sx, out float sy)
        {
            Vector3 rF = Vector3.Normalize(Vector3.Cross(_fwd, Vector3.UnitY));
            Vector3 w = _fwd * ly + rF * lx;
            sx = Vector3.Dot(w, _r3);
            sy = Vector3.Dot(w, _f3);
        }

        private void TryHookFieldCamera()
        {
            if (_fldCamSearchCooldown-- > 0) return;
            _fldCamSearchCooldown = 30;
            Gfd.LateBind();
            nint task = Gfd.FindTask("field camera CTRL");
            if (task == 0)
            {
                if (!_searchedFldCam) Log("Waiting for 'field camera CTRL' task...");
                _searchedFldCam = true;
                return;
            }
            nint fn = *(nint*)(task + Gfd.TASK_UPDATE_FN);
            if (fn == 0) return;
            _fldCamHook = _hooks!.CreateHook<TaskUpdateFn>(FieldCameraUpdate, fn).Activate();
            Log($"Hooked field camera update @ 0x{fn:X} (task 0x{task:X})");
        }

        private ulong FieldCameraUpdate(nint task, float delta)
        {
            nint cam = 0;
            try
            {
                nint work = *(nint*)(task + Gfd.TASK_MAIN_WORK);
                if (work != 0) cam = *(nint*)(work + Gfd.FLDCAM_GFD_CAMERA);
                if (cam == 0) cam = Gfd.CurrentSceneCamera();
                // Give the game back the view it produced itself, so our override never feeds into its logic.
                if (cam != 0 && _have3p && _overrodeCam == cam) Gfd.WriteView(cam, _view3p);
            }
            catch (Exception e) { Log("Pre-update error: " + e.Message); }

            ulong ret = _fldCamHook!.OriginalFunction(task, delta);
            _frame++;
            _fldCamTicks = Environment.TickCount64;
            try { EnsureViewCallback(); } catch { }
            _overrodeCam = 0;
            try
            {
                if (cam != 0)
                {
                    _view3p = Gfd.ReadView(cam);
                    _have3p = true;
                }
                AfterFieldCamera(task, cam, delta);
            }
            catch (Exception e) { Log("Error: " + e.Message); }
            return ret;
        }

        // ------------------------------------------------------------------ pad remapping

        private void ProcessPad(nint r)
        {
            ushort* p = (ushort*)r;
            float rx = ((p[1] & 0xFF) - 127.5f) / 127.5f;
            float ry = (127.5f - (p[2] & 0xFF)) / 127.5f;
            const float dz = 0.08f;
            if (MathF.Abs(rx) < dz) rx = 0;
            if (MathF.Abs(ry) < dz) ry = 0;
            // several pads may be polled per frame; keep the strongest input
            if (_padFrame != _frame) { _padRX = rx; _padRY = ry; _padFrame = _frame; }
            else
            {
                if (MathF.Abs(rx) > MathF.Abs(_padRX)) _padRX = rx;
                if (MathF.Abs(ry) > MathF.Abs(_padRY)) _padRY = ry;
            }

            _trPadLX = p[3] & 0xFF; _trPadLY = p[4] & 0xFF;
            if (CarSteerActive() && _configuration.DebugLog && !_kbPadLogged && Input.GameHasFocus()
                && (Input.IsKeyDown(0x57) || Input.IsKeyDown(0x41) || Input.IsKeyDown(0x44)))
            {
                bool moved = MathF.Abs((p[3] & 0xFF) - 127.5f) > 30 || MathF.Abs((p[4] & 0xFF) - 127.5f) > 30;
                if (moved) { _kbPadLogged = true; Log("[car steer] keyboard WASD arrives through the pad data - steering remap applies to it"); }
                else if (++_kbPadMiss == 120) Log("[car steer] keyboard WASD does NOT show up in this pad's data (may be another pad slot)");
            }
            if (CarSteerActive())
            {
                p[1] = 128; p[2] = 128;                       // right stick = our look, not the chase camera
                if (_frame - _xiRemapFrame < 4) return;       // already steered at the XInput level
                float cx = ((p[3] & 0xFF) - 127.5f) / 127.5f;
                float cy = (127.5f - (p[4] & 0xFF)) / 127.5f;
                if (MathF.Abs(cx) < 0.06f) cx = 0; if (MathF.Abs(cy) < 0.06f) cy = 0;
                CarSteer(cx, cy, out float vx, out float vy);
                p[3] = (ushort)((p[3] & 0xFF00) | (ushort)Math.Clamp((int)MathF.Round(127.5f + vx * 127.5f), 0, 255));
                p[4] = (ushort)((p[4] & 0xFF00) | (ushort)Math.Clamp((int)MathF.Round(127.5f - vy * 127.5f), 0, 255));
                return;
            }
            if (!_controlActive || _configuration.UseGameCameraRotation) return;
            if (_frame - _xiRemapFrame < 4) return; // already remapped at the XInput level

            // The right stick belongs to the first person camera now: neutralise it for the game.
            p[1] = 128;
            p[2] = 128;

            if (!_configuration.RotateMovementInput) return;
            // Rotate the left stick from "first person view" space into "game camera" space.
            float lx = ((p[3] & 0xFF) - 127.5f) / 127.5f;
            float ly = (127.5f - (p[4] & 0xFF)) / 127.5f;
            if (lx * lx + ly * ly < 0.02f) return;
            RotateStick(lx, ly, out float sx, out float sy);
            p[3] = (ushort)Math.Clamp((int)MathF.Round(127.5f + sx * 127.5f), 0, 255);
            p[4] = (ushort)Math.Clamp((int)MathF.Round(127.5f - sy * 127.5f), 0, 255);
        }

        // ------------------------------------------------------------------ main logic

        private void AfterFieldCamera(nint task, nint cam, float delta)
        {
            var cfg = _configuration;
            float dt = (delta > 0 && delta < 0.25f) ? delta : 1f / 60f;
            _lastDt = dt;

            Input.Update();
            PollToggle(cfg);

            nint work = *(nint*)(task + Gfd.TASK_MAIN_WORK);
            _fldWork = work;
            if (work == 0 || cam == 0) { _controlActive = false; return; }

            // game camera basis (what player movement is relative to)
            if (!Matrix4x4.Invert(_view3p, out var world3p)) return;
            Vector3 eye3p = world3p.Translation;
            Vector3 fwd3p = Vector3.Normalize(-new Vector3(world3p.M31, world3p.M32, world3p.M33));
            Vector3 f3 = new(fwd3p.X, 0, fwd3p.Z);
            if (f3.LengthSquared() > 1e-6f)
            {
                _f3 = Vector3.Normalize(f3);
                _r3 = Vector3.Normalize(Vector3.Cross(_f3, Vector3.UnitY));
            }

            UpdateCharacterNodes(work, cfg);
            UpdateVehicleNodes();
            if (cfg.DebugLog) ReadFadeTrace();
            if (cfg.VerboseDiagnostics) TraceMovement();
            if (cfg.VerboseDiagnostics && _meshDumpCountdown >= 0 && _meshDumpCountdown-- == 0) DumpMeshes("after-toggle");

            if (cfg.VerboseDiagnostics && ++_diagCounter % 300 == 1) LogDiagnostics(work, cam, delta);

            // Which camera state are we in? (one debounced state machine - see CameraState.cs)
            uint flag = *(uint*)(work + Gfd.FLDCAM_FLAG);
            _fldLocked = (flag & Gfd.FLDCAM_FLAG_CAMERA_LOCKED) != 0;
            var st = EvaluateState();
            // a head must exist under the CURRENT target this frame (the state machine debounces for 120 ms; the Mementos
            // car becomes the target with no head - nothing of first person may act on it, not even for one frame)
            bool allowed = st == CamState.Gameplay && _headNode != 0;
            // v0.19: Mementos car - drawn here too, but nothing of the body control / visibility applies
            Vector3 carFwd = default;
            bool vehicle = st == CamState.Vehicle && _headNode == 0 && VehicleForward(out carFwd);

            float target = allowed || vehicle ? 1f : 0f;
            // the render callback has taken over the view (scene look-around, or first person held through a transition)
            if (st == CamState.SceneLook || (st == CamState.Transition && cfg.HoldFirstPersonInTransitions && _lookActive)) _blend = 0f;
            float step = cfg.BlendTime <= 0.01f ? 1f : dt / cfg.BlendTime;
            _blend = target > _blend ? MathF.Min(target, _blend + step) : MathF.Max(target, _blend - step);
            _controlActive = allowed && _blend > 0f;
            MaintainVisibility(fromRender: false);

            if (_blend <= 0f)
            {
                RestoreNearClip();
                _haveSmoothed = false;
                _haveMouse = false;
                return;
            }

            if (_needFacingInit)
            {
                _needFacingInit = false;
                _fwd = vehicle ? carFwd : cfg.UseGameCameraRotation ? _f3 : CharacterFacing() ?? _f3;
                _pitch = 0;
                _vehYaw = 0; _vehYawSmoothed = 0; _vehHaveLast = false; _carYawHave = false; _steerCur = 0;
            }
            // in the car the view turns with the car: look direction = car heading + the player's look offset
            // v0.20.13: in the car the view looks where the game's chase camera looks. The game steers relative to that
            // camera (stick/WASD); a view locked to the car's heading made every non-forward input turn the car, which
            // turned the view, which changed what the input meant -> the view spun on S/W. Turning the view (right stick
            // / mouse) turns the game's camera, exactly as in third person.
            // v0.20.21: in the car the look offset is the player's own (mouse / right stick / arrow keys), clamped to
            // +-CarYawLimit around the car's heading. It no longer follows the game's chase camera: that camera wraps
            // around (+180 -> -180), which made the view snap to the other side while holding a direction.
            if (vehicle) _fwd = RotateYaw(carFwd, _vehYaw);

            // ---- look input ----
            float lookX = 0, lookY = 0;
            bool focused = Input.GameHasFocus();
            bool inControl = vehicle || Environment.TickCount64 - _lastPcMoveTicks < 150;   // the game ran the player movement update (or driving)
            if (focused)
            {
                bool padFresh = _padHook != null && _frame - _padFrame < 4;
                if (Input.HasController) { lookX = Input.RightStickX(); lookY = Input.RightStickY(); }
                else if (padFresh) { lookX = _padRX; lookY = _padRY; }
                if (cfg.KeyboardLook && inControl)
                {
                    if (Input.IsKeyDown(0x21) || Input.IsKeyDown(0x26)) lookY += 1f;   // PageUp / Up
                    if (Input.IsKeyDown(0x22) || Input.IsKeyDown(0x28)) lookY -= 1f;   // PageDown / Down
                    if (Input.IsKeyDown(0x25)) lookX -= 1f;                             // Left
                    if (Input.IsKeyDown(0x27)) lookX += 1f;                             // Right
                }
                lookX = Math.Clamp(lookX, -1f, 1f);
                lookY = Math.Clamp(lookY, -1f, 1f);
            }
            if (cfg.InvertY) lookY = -lookY;

            // v0.18.3: mouse (and keyboard) look only while the player is in control. When a conversation starts and
            // ends, P5R moves its own on-screen cursor for the dialogue UI; that jump was read as mouse movement and
            // turned the view each time ("the camera shifts to a different direction when talking"). Arrow keys select
            // dialogue choices. The mouse reference is dropped while not in control, so regaining control cannot jump.
            float mouseX = 0, mouseY = 0;
            if (inControl != _lastInControl) { _lastInControl = inControl; _controlChangeTicks = Environment.TickCount64; _inControlFlips++; }
            if (cfg.MouseLook && focused && Input.GetCursor(out var mp))
            {
                // v0.20.32: movement = what happened before each game warp + movement since the last reference.
                // Only the 0.3 s around a control change (conversation start / end) is ignored, where the dialogue UI
                // moves the cursor itself.
                float dx = 0, dy = 0;
                lock (s_mouseLock)
                {
                    if (s_mRefValid) { dx = s_mAccX + mp.X - s_mRefX; dy = s_mAccY + mp.Y - s_mRefY; }
                    s_mAccX = 0; s_mAccY = 0; s_mRefX = mp.X; s_mRefY = mp.Y; s_mRefValid = true;
                }
                bool quiet = Environment.TickCount64 - _controlChangeTicks < 300;
                if (!quiet && MathF.Abs(dx) < 400 && MathF.Abs(dy) < 400) { mouseX = dx; mouseY = dy; }
                if (cfg.InvertY) mouseY = -mouseY;
            }
            else lock (s_mouseLock) { s_mRefValid = false; s_mAccX = 0; s_mAccY = 0; }
            _mouseSumX += MathF.Abs(mouseX);
            if (cfg.DebugLog && Environment.TickCount64 - _mouseDiagTicks > 1000)
            {
                _mouseDiagTicks = Environment.TickCount64;
                bool wasd = Input.IsKeyDown(0x57) || Input.IsKeyDown(0x41) || Input.IsKeyDown(0x53) || Input.IsKeyDown(0x44);
                if (_mouseSumX > 0 || s_warpCount > 0 || wasd)
                    Log($"[mouse] last 1 s: |dx| {_mouseSumX:F0}, game cursor warps {s_warpCount}, control flips {_inControlFlips}, inControl {inControl}, WASD {wasd}");
                _mouseSumX = 0; s_warpCount = 0; _inControlFlips = 0;
            }

            const float deg = MathF.PI / 180f;
            float yawDeltaApplied = 0f;
            if (cfg.UseGameCameraRotation)
                _fwd = _f3;
            else
            {
                float yawDelta = (lookX * cfg.YawSpeed * dt + mouseX * cfg.MouseSensitivity) * deg;
                yawDeltaApplied = yawDelta;
                if (yawDelta != 0 && !vehicle)
                {
                    Vector3 rF = Vector3.Normalize(Vector3.Cross(_fwd, Vector3.UnitY));
                    _fwd = Vector3.Normalize(_fwd * MathF.Cos(yawDelta) + rF * MathF.Sin(yawDelta));
                }
            }
            // v0.20.14: separate, realistic look limits (walking) / car limits
            float upLim = (vehicle ? Math.Clamp(cfg.CarPitchLimit, 1f, 89f) : Math.Clamp(cfg.LookUpMax, 1f, 89f)) * deg;
            float downLim = (vehicle ? Math.Clamp(cfg.CarPitchLimit, 1f, 89f) : Math.Clamp(cfg.LookDownMax, 1f, 89f)) * deg;
            _pitch = Math.Clamp(_pitch + (lookY * cfg.PitchSpeed * dt - mouseY * cfg.MouseSensitivity) * deg, -downLim, upLim);

            if (vehicle)
            {
                float vlim = Math.Clamp(cfg.CarYawLimit, 0f, 180f) * deg;
                _vehYaw = Math.Clamp(_vehYaw + yawDeltaApplied, -vlim, vlim);
                _fwd = RotateYaw(carFwd, _vehYaw);
            }

            // ---- eye position ----
            Vector3 eyeFp;
            if (vehicle)
            {
                if (!VehicleEye(cfg, out eyeFp)) return;
                // v0.20.18: further ahead at speed (dash stretches the car body back over the camera)
                Vector3 fp0 = Gfd.NodeWorldPos(_vehFront);
                Vector3 dv = fp0 - _vehLastPos; dv.Y = 0;
                float vs = _vehHaveLast && dt > 0 ? dv.Length() / dt : 0f;
                _vehLastPos = fp0; _vehHaveLast = true;
                if (vs > 4000f) vs = 0f;
                float sp01 = Math.Clamp((vs - 100f) / 900f, 0f, 1f);
                float kc = 1f - MathF.Exp(-dt / 0.2f);
                _vehAheadSmoothed += (cfg.CarMoveAhead * sp01 - _vehAheadSmoothed) * kc;
                eyeFp += carFwd * _vehAheadSmoothed;
                {
                    float hy = MathF.Atan2(carFwd.X, carFwd.Z);
                    if (_carYawHave && dt > 0)
                    {
                        float yr = MathF.IEEERemainder(hy - _carYawPrev, 2 * MathF.PI) / dt * 180f / MathF.PI;
                        _steerAcc += MathF.Abs(yr); _steerAccIn += MathF.Abs(_steerDiagIn); _steerAccN++;
                    }
                    _carYawPrev = hy; _carYawHave = true;
                    if (cfg.DebugLog && Environment.TickCount64 - _steerLogTicks > 1000 && _steerAccN > 0)
                    {
                        _steerLogTicks = Environment.TickCount64;
                        if (_steerAccIn / _steerAccN > 0.02f)
                            Log($"[car steer] avg steer {_steerAccIn / _steerAccN:F2} of {cfg.CarSteerAngle:F0} deg, car turned {_steerAcc / _steerAccN:F0} deg/s");
                        _steerAcc = 0; _steerAccIn = 0; _steerAccN = 0;
                    }
                }
                if (cfg.DebugLog && Environment.TickCount64 - _vehSpeedLog > 3000 && vs > 50f) { _vehSpeedLog = Environment.TickCount64; Log($"car speed {vs:F0} u/s, camera +{_vehAheadSmoothed:F0}, pcMove ran {Environment.TickCount64 - _lastPcMoveTicks} ms ago"); }
            }
            else
            {
                if (!TryGetEyeBase(work, cfg, out Vector3 basePos)) return;
                if (!_haveSmoothed) { _stabGameplay.Reset(); _haveSmoothed = true; }
                basePos = _stabGameplay.Apply(_headNode, basePos, dt, cfg.HeadBobSmoothing);
                // v0.20.14: looking down moves the eye forward over the chest (no view down through the collar)
                float down01 = _pitch < 0 ? MathF.Min(1f, -_pitch / downLim) : 0f;
                // v0.20.16: the whole head is drawn again; the camera stays in front of the face and moves further ahead
                // while moving (full MoveAhead at sprint speed) so the leaning / bobbing head never clips into view
                // v0.20.18: ramps over walk -> run -> sprint (sprint gets the full amount)
                float move01 = Math.Clamp((_stabGameplay.Speed - 40f) / 760f, 0f, 1f);
                move01 = MathF.Sqrt(move01);
                float k = 1f - MathF.Exp(-dt / 0.15f);
                _moveAheadSmoothed += (cfg.MoveAheadMax * move01 - _moveAheadSmoothed) * k;
                eyeFp = basePos + _fwd * (cfg.CameraAhead + _moveAheadSmoothed + cfg.LookDownForward * down01);
            }
            Vector3 dirFp = _fwd * MathF.Cos(_pitch) + Vector3.UnitY * MathF.Sin(_pitch);

            // ---- blend & write ----
            float t = _blend * _blend * (3f - 2f * _blend);
            Vector3 eye = Vector3.Lerp(eye3p, eyeFp, t);
            Vector3 dir = Vector3.Normalize(Vector3.Lerp(fwd3p, dirFp, t));
            if (!Gfd.IsFinite(eye) || !Gfd.IsFinite(dir)) return;
            // v0.19.2: the first-person view is DRAWN by the render callback (OnView) and is no longer left in the
            // game's camera object. It only goes into the camera for the player-movement update (the game moves the
            // player relative to the camera), and FldPCMoveUpdate takes it out again right after. Before, it stayed in
            // the camera for a whole frame: when the Mementos car took over, the game set up the car and its camera from
            // a camera sitting inside Joker's head (distance 0 to the target) -> crash a moment later, only in first person.
            var fpMatrix = Matrix4x4.CreateLookAt(eye, eye + dir, Vector3.UnitY);
            _fpView = fpMatrix; _fpViewTicks = Environment.TickCount64;
            if (allowed && inControl && !vehicle)
            {
                Gfd.WriteView(cam, fpMatrix);
                _overrodeCam = cam;
            }

            if (cfg.FieldOfView > 1f)
            {
                float fov = Gfd.Safe<float>(cam + Gfd.CAMERA_FOVY);
                float newFov = fov + (cfg.FieldOfView - fov) * t;
                if (MathF.Abs(newFov - fov) > 0.001f && Gfd.Readable(cam + Gfd.CAMERA_FOVY, 0x14))
                {
                    *(float*)(cam + Gfd.CAMERA_FOVY) = newFov;
                    *(int*)(cam + Gfd.CAMERA_DIRTY) |= 1;
                }
            }
            ApplyNearClip(cam, cfg, t);
            if (allowed && t > 0.5f) { Visibility.KeepFace = cfg.KeepFaceMesh; _visibility.Apply(_targetNode, cfg.KeepBodyVisible, cfg.HideHead, IsAttachedModel); SetFirstPersonMesh(_headNode); }
            _gameplayWroteTicks = Environment.TickCount64;
        }

        // ------------------------------------------------------------------ character / head

        private void UpdateCharacterNodes(nint work, Config cfg)
        {
            nint target = *(nint*)(work + Gfd.FLDCAM_TARGET_NODE);
            if (target != _targetNode)
            {
                _targetNode = target;
                _headNode = 0; _modelRoot = 0; _eyeL = 0; _eyeR = 0; _headName = "";
                _headSearchCooldown = 0;
                // map change: restore what we changed (validated - pieces that were freed are skipped, reused ones restored)
                _visibility.RestoreAll();
            }
            // validate the cached head (nodes get freed / outfits swapped on map change)
            if (_headNode != 0 && (!Gfd.Readable(_headNode, 0x120) || Gfd.NodeName(_headNode) != _headName)) { _headNode = 0; _modelRoot = 0; _eyeL = 0; _eyeR = 0; }
            if (_headNode == 0 && _targetNode != 0 && _headSearchCooldown-- <= 0)
            {
                _headSearchCooldown = 120;
                FindHead(cfg);
            }
        }

        /// <summary>Attachments (Morgana in the bag, props) are separate models with their own "RootNode".</summary>
        private static bool IsAttachedModel(string name, int depth) => depth > 2 && name == "RootNode";

        private nint _noHeadLogged;

        private void FindHead(Config cfg)
        {
            // The camera target node is the character's model root ("" -> "" -> RootNode -> root -> rot -> Bip01 ...).
            nint root = _targetNode;
            nint head = 0;
            string headName = "";
            int bestScore = int.MaxValue;
            Gfd.WalkNodes(root, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (IsAttachedModel(name, d)) return Gfd.Walk.SkipChildren;
                int score = name switch
                {
                    "Bip01 Head" => 0,
                    _ when name.EndsWith(" Head", StringComparison.OrdinalIgnoreCase) => 1,
                    _ => int.MaxValue
                };
                if (score < bestScore) { bestScore = score; head = n; headName = name; }
                return Gfd.Walk.Continue;
            }, 6000);

            if (head == 0)
            {
                // logged (and dumped) once per target - the Mementos car is a target without a head
                if (_noHeadLogged != _targetNode)
                {
                    _noHeadLogged = _targetNode;
                    Log($"No head bone found under target node (name '{Gfd.NodeName(_targetNode)}'). Using Eye height fallback.");
                    if (cfg.VerboseDiagnostics) DumpNodes(_targetNode);
                }
                return;
            }
            _headNode = head; _headName = headName; _modelRoot = root;

            // eye bones inside the head (b r eye00 / b l eye00 on Joker)
            _eyeL = _eyeR = 0;
            Gfd.WalkNodes(head, (n, d) =>
            {
                string name = Gfd.NodeName(n).ToLowerInvariant();
                if (IsAttachedModel(Gfd.NodeName(n), d + 3)) return Gfd.Walk.SkipChildren;
                if (name.Contains("eye00") || name == "b r eye" || name == "b l eye")
                {
                    if (name.Contains(" r ") && _eyeR == 0) _eyeR = n;
                    else if (name.Contains(" l ") && _eyeL == 0) _eyeL = n;
                }
                return Gfd.Walk.Continue;
            }, 1500);

            Log($"Head bone: '{headName}' (0x{head:X}), eyes: {(_eyeL != 0 && _eyeR != 0 ? $"'{Gfd.NodeName(_eyeL)}' + '{Gfd.NodeName(_eyeR)}'" : "not found")}");
            if (cfg.VerboseDiagnostics) DumpNodes(_targetNode);
        }

        private static void DumpNodes(nint root)
        {
            var sb = new System.Text.StringBuilder();
            int c = 0;
            Gfd.WalkNodes(root, (n, d) =>
            {
                sb.Append(new string(' ', Math.Min(d, 20) * 2)).Append('[').Append(Gfd.NodeName(n)).Append(']');
                nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                for (int i = 0; obj != 0 && i < 8 && Gfd.Readable(obj, 0x48); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                    sb.Append($" obj{*(int*)obj}@{obj:X}");
                sb.Append($" pos={Gfd.NodeWorldPos(n)}\n");
                return ++c < 1200 ? Gfd.Walk.Continue : Gfd.Walk.Stop;
            }, 1200);
            FileLog.Write("Node dump:\n" + sb, false);
        }

        /// <summary>Raw dump of every mesh/geometry object in the controlled character (for finding the fade).</summary>
        private void DumpMeshes(string label)
        {
            if (_targetNode == 0) return;
            var sb = new System.Text.StringBuilder();
            int count = 0;
            Gfd.WalkNodes(_targetNode, (n, d) =>
            {
                if (IsAttachedModel(Gfd.NodeName(n), d)) return Gfd.Walk.SkipChildren;
                nint obj = *(nint*)(n + Gfd.NODE_OBJECT_HEAD);
                for (int i = 0; obj != 0 && i < 8 && count < 24 && Gfd.Readable(obj, 0x48); i++, obj = *(nint*)(obj + Gfd.OBJECT_NEXT))
                {
                    int id = *(int*)obj;
                    if (id != 2 && id != 4) continue; // mesh, geometry
                    count++;
                    sb.Append($"\n  [{Gfd.NodeName(n)}] obj{id}@{obj:X}").Append(Gfd.Hex(obj, id == 2 ? 0x1C0 : 0x100));
                }
                return Gfd.Walk.Continue;
            }, 3000);
            nint node = _targetNode;
            sb.Append("\n  targetNode").Append(Gfd.Hex(node, 0x130));
            if (_pcWork != 0) sb.Append("\n  pcWork").Append(Gfd.Hex(_pcWork, 0x800));
            if (_fldWork != 0) sb.Append("\n  fldCamWork").Append(Gfd.Hex(_fldWork, 0x400));
            FileLog.Write($"MESHDUMP {label} fp={_wantFirstPerson} blend={_blend:F2}:{sb}", false);
        }

        private bool TryGetEyeBase(nint work, Config cfg, out Vector3 pos)
        {
            if (_eyeL != 0 && _eyeR != 0 && _headNode != 0)
            {
                // horizontal: centre of the head (does not swing around when the body turns); vertical: eye height
                Vector3 eyes = (Gfd.NodeWorldPos(_eyeL) + Gfd.NodeWorldPos(_eyeR)) * 0.5f;
                Vector3 head = Gfd.NodeWorldPos(_headNode);
                pos = new Vector3(head.X, eyes.Y + cfg.EyeOffsetFromEyes, head.Z);
                if (Gfd.IsFinite(pos) && pos != Vector3.Zero) return true;
            }
            if (_headNode != 0)
            {
                pos = Gfd.NodeWorldPos(_headNode);
                if (Gfd.IsFinite(pos) && pos != Vector3.Zero) { pos.Y += cfg.EyeOffsetFromHead; return true; }
            }
            if (_targetNode != 0)
            {
                pos = Gfd.NodeWorldPos(_targetNode);
                if (Gfd.IsFinite(pos) && pos != Vector3.Zero) { pos.Y += cfg.EyeHeight; return true; }
            }
            pos = Gfd.ReadVec3(work + Gfd.FLDCAM_TARGET_POS_REAL);
            pos.Y += cfg.EyeHeight;
            return Gfd.IsFinite(pos) && pos != Vector3.Zero;
        }

        /// <summary>Forward direction of the character (model root Z axis, flattened).</summary>
        private Vector3? CharacterFacing()
        {
            nint n = _modelRoot != 0 ? _modelRoot : _targetNode;
            if (n == 0) return null;
            var m = Gfd.NodeWorld(n);
            Vector3 z = new(m.M31, 0, m.M33);
            if (_configuration.CharacterFacesNegativeZ) z = -z;
            if (z.LengthSquared() < 1e-6f || !Gfd.IsFinite(z)) return null;
            return Vector3.Normalize(z);
        }

        // ------------------------------------------------------------------ body rotation

        /// <summary>
        /// Turns the player through the game's own rotation setter (the same call the walking/turning states make), so
        /// the character's real orientation changes: movement, animation, collision and the third-person camera see it.
        /// Movement: see PreMove/PostMove (rotation = move direction during the game's update, view direction otherwise).
        /// </summary>
        /// <summary>
        /// v0.18.2 crash fix: only touch the character's rotation when this player-movement work really belongs to the
        /// character first person is attached to, checked in THIS frame. When the Mementos car takes over, the field
        /// camera switches its target to the car and the player-movement work becomes the car's; the old check (model
        /// pointer != 0) passed for the car, so for a few frames the rotation setter and the dirty flag were written into
        /// the car's data (different layout) -> memory corruption -> crash a moment later.
        /// </summary>
        private bool CharaReady(out nint chara)
        {
            chara = _pcWork + PC_CHARA;
            if (_pcWork == 0 || !Gfd.Readable(chara, CHARA_ROTATION + 0x10) || !Gfd.Readable(chara + CHARA_DIRTY, 8)) return false;
            if (*(nint*)chara == 0) return false;                                   // the game checks the model pointer too
            // the field camera must still target the model whose head we found (the car is a different target)
            if (_fldWork == 0 || !Gfd.Readable(_fldWork + Gfd.FLDCAM_TARGET_NODE, 8)) return false;
            nint target = *(nint*)(_fldWork + Gfd.FLDCAM_TARGET_NODE);
            if (target == 0 || target != _targetNode) return false;
            if (_headNode == 0 || !Gfd.NodeOk(_headNode) || Gfd.NodeName(_headNode) != _headName) return false;
            // and the stored rotation must look like a character rotation (unit quaternion)
            Quaternion q = *(Quaternion*)(chara + CHARA_ROTATION);
            float l = q.LengthSquared();
            if (!float.IsFinite(l) || l < 0.95f || l > 1.05f) return false;
            return true;
        }

        // ---- v0.20.19: car reverse ----
        private long _vehicleSinceTicks; private CamState _vehLastState;
        private bool _carYawChecked, _carYawOk; private nint _carYawCheckedFor;

        /// <summary>The player chara is the car, stable (no hand-over in progress) and its rotation matches the car's axles.</summary>
        private bool CarReady(out nint chara)
        {
            chara = _pcWork + PC_CHARA;
            if (_state != CamState.Vehicle || Environment.TickCount64 - _vehicleSinceTicks < 1000) return false;
            if (_pcWork == 0 || !Gfd.Readable(chara, CHARA_ROTATION + 0x10) || !Gfd.Readable(chara + CHARA_DIRTY, 8)) return false;
            if (*(nint*)chara == 0) return false;
            if (_fldWork == 0 || !Gfd.Readable(_fldWork + Gfd.FLDCAM_TARGET_NODE, 8)) return false;
            nint target = *(nint*)(_fldWork + Gfd.FLDCAM_TARGET_NODE);
            if (target == 0 || target != _targetNode || target != _vehTarget || _headNode != 0) return false;
            if (!VehicleForward(out Vector3 carFwd)) return false;
            Quaternion q = *(Quaternion*)(chara + CHARA_ROTATION);
            float l = q.LengthSquared();
            if (!float.IsFinite(l) || l < 0.95f || l > 1.05f) return false;
            // the chara's rotation must be the car's heading (proves this chara object drives the car)
            Vector3 f = Vector3.Transform(Vector3.UnitZ, q); f.Y = 0;
            if (f.LengthSquared() < 1e-4f) return false;
            float ang = MathF.Abs(SignedYaw(carFwd, Vector3.Normalize(f)));
            bool match = ang < 20f * MathF.PI / 180f;
            if (_carYawCheckedFor != target) { _carYawCheckedFor = target; _carYawChecked = false; }
            if (!_carYawChecked) { _carYawChecked = true; _carYawOk = match; Log($"Car reverse: player rotation {(match ? "matches" : "does NOT match")} the car heading (diff {ang * 180f / MathF.PI:F0} deg){(match ? "" : " - reverse disabled for this car")}"); }
            return _carYawOk && match;
        }

        private float _steerCur, _steerDiagIn; private long _steerTs;
        private float _carYawPrev; private bool _carYawHave; private long _steerLogTicks; private float _steerAcc, _steerAccIn; private int _steerAccN;
        private bool _kbPadLogged; private int _kbPadMiss;
        private int _carRevLogs; private float _carRevSet; private bool _carNotReadyLogged;
        // diagnostic: which float in the player work follows the car heading (the car's own yaw, if it keeps one)
        private List<(int Off, int Kind)>? _yawCand; private float _yawScanStart, _yawScanMaxDiff; private bool _yawScanDone; private nint _yawScanWork;
        private void CarYawScan()
        {
            if (_yawScanDone || !CarReady(out _) || !VehicleForward(out Vector3 cf)) return;
            nint w = _pcWork; const int size = 0x6000;
            if (!Gfd.Readable(w, size)) return;
            float h = MathF.Atan2(cf.X, cf.Z);
            bool Match(float v, int kind)
            {
                if (!float.IsFinite(v)) return false;
                float x = kind switch { 0 => v, 1 => v * MathF.PI / 180f, _ => v + MathF.PI };
                return MathF.Abs(MathF.IEEERemainder(x - h, 2 * MathF.PI)) < 0.05f;
            }
            if (_yawCand == null || _yawScanWork != w)
            {
                _yawScanWork = w; _yawCand = new(); _yawScanStart = h; _yawScanMaxDiff = 0;
                for (int o = 0; o < size; o += 4)
                {
                    float v = *(float*)(w + o);
                    if (MathF.Abs(v) < 1e-4f) continue;
                    for (int k = 0; k < 3; k++) if (Match(v, k)) _yawCand.Add((o, k));
                }
                return;
            }
            _yawCand.RemoveAll(c => !Match(*(float*)(w + c.Off), c.Kind));
            _yawScanMaxDiff = MathF.Max(_yawScanMaxDiff, MathF.Abs(MathF.IEEERemainder(h - _yawScanStart, 2 * MathF.PI)));
            if (_yawScanMaxDiff > 1.2f || _yawCand.Count == 0)
            {
                _yawScanDone = true;
                Log($"[car yaw scan] floats in the player work that follow the car heading: " +
                    (_yawCand.Count == 0 ? "none" : string.Join(", ", _yawCand.Take(20).Select(c => $"+0x{c.Off:X}({(c.Kind == 0 ? "rad" : c.Kind == 1 ? "deg" : "rad+pi")})"))));
            }
        }

        private static float RawYaw(nint chara)
        {
            Vector3 f = Vector3.Transform(Vector3.UnitZ, *(Quaternion*)(chara + CHARA_ROTATION));
            return MathF.Atan2(f.X, f.Z);
        }

        private void SetRawYaw(nint chara, float yaw)
        {
            Quaternion q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            _setCharaRotation(chara, &q);
            *(ulong*)(chara + CHARA_DIRTY) |= 0x100000000UL;
        }

        /// <summary>Stick pulled back: the car is pointed along the (backward) movement direction for this movement
        /// update only; it is turned back to its real heading right after, so it moves backwards facing forward.</summary>
        private bool CarPreMove(out float yawBefore)
        {
            yawBefore = 0;
            Vector2 stick = Input.LeftStick();
            if (stick.Y > -0.35f) return false;                         // only when pulling back
            if (!CarReady(out nint chara))
            {
                if (!_carNotReadyLogged) { _carNotReadyLogged = true; Log($"[car reverse] back pressed, but the car is not ready (stable {Environment.TickCount64 - _vehicleSinceTicks} ms, target ok {_targetNode == _vehTarget}, yaw ok {_carYawOk})"); }
                return false;
            }
            if (!VehicleForward(out Vector3 carFwd)) return false;
            Vector3 right = Vector3.Normalize(Vector3.Cross(carFwd, Vector3.UnitY));
            Vector3 dir = carFwd * stick.Y + right * stick.X;
            if (dir.LengthSquared() < 1e-6f) return false;
            dir = Vector3.Normalize(dir);
            yawBefore = RawYaw(chara);
            _carRevSet = MathF.Atan2(dir.X, dir.Z);
            SetRawYaw(chara, _carRevSet);
            return true;
        }

        private float CharaYaw(nint chara)
        {
            Vector3 f = Vector3.Transform(Vector3.UnitZ, *(Quaternion*)(chara + CHARA_ROTATION));
            return MathF.Atan2(f.X, f.Z);
        }

        private void SetCharaYaw(nint chara, float yaw)
        {
            if (_configuration.CharacterFacesNegativeZ) yaw += MathF.PI;
            Quaternion q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            _setCharaRotation(chara, &q);
            *(ulong*)(chara + CHARA_DIRTY) |= 0x100000000UL;
            _bodySetCount++;
        }

        private float ViewYaw => MathF.Atan2(_fwd.X, _fwd.Z);

        /// <summary>
        /// Before the player update: point the character's real rotation in the direction the stick pushes, relative to
        /// the first-person view. The game's movement always walks along the body facing (with its own collision,
        /// physics and walk/run animations), so this makes it move forward / backward / sideways / diagonally exactly
        /// as pushed, without its usual turn-around.
        /// </summary>
        private bool PreMove()
        {
            if (!CharaReady(out nint chara)) return false;
            Vector2 stick = Input.LeftStick();
            if (stick.LengthSquared() < 0.01f) return false;
            Vector3 right = Vector3.Normalize(Vector3.Cross(_fwd, Vector3.UnitY));
            Vector3 dir = _fwd * stick.Y + right * stick.X;
            if (dir.LengthSquared() < 1e-6f) return false;
            dir = Vector3.Normalize(dir);
            _moveYaw = MathF.Atan2(dir.X, dir.Z);
            SetCharaYaw(chara, _moveYaw);
            return true;
        }

        /// <summary>
        /// After the player update: the body faces the view direction again. While moving this is instant (so the
        /// character keeps looking where the camera looks while it walks sideways/backwards); while standing it turns
        /// at BodyTurnSpeed so right-stick turning looks smooth.
        /// </summary>
        private void PostMove(bool moving)
        {
            if (!CharaReady(out nint chara)) return;
            float target = ViewYaw;
            float cur = CharaYaw(chara);
            if (_configuration.CharacterFacesNegativeZ) cur -= MathF.PI;
            float diff = MathF.IEEERemainder(target - cur, 2 * MathF.PI);
            if (MathF.Abs(diff) < 0.002f) return;
            float yaw = target;
            float headLim = _configuration.HeadYawLimit * MathF.PI / 180f;
            if (!moving && headLim > 0f && headLim < MathF.PI)
            {
                // v0.20.14: standing still the head turns on its own up to HeadYawLimit; past that the body follows
                // just enough to keep the head inside the limit
                if (MathF.Abs(diff) <= headLim) return;
                SetCharaYaw(chara, target - MathF.Sign(diff) * headLim);
                return;
            }
            if (!moving && _configuration.BodyTurnSpeed > 0)
            {
                float maxStep = _configuration.BodyTurnSpeed * MathF.PI / 180f * _lastDt;
                if (MathF.Abs(diff) > maxStep) yaw = cur + MathF.Sign(diff) * maxStep;
            }
            SetCharaYaw(chara, yaw);
        }

        private float _moveYaw;
        private bool _lastInControl; private long _controlChangeTicks;
        private float _moveAheadSmoothed, _vehYawSmoothed, _vehAheadSmoothed;
        private Vector3 _vehLastPos; private bool _vehHaveLast; private long _vehSpeedLog;

        // ------------------------------------------------------------------ own character geometry

        private float BodyVsView()
        {
            if (_pcWork == 0 || !Gfd.Readable(_pcWork + PC_CHARA + CHARA_ROTATION, 16)) return float.NaN;
            var q = *(Quaternion*)(_pcWork + PC_CHARA + CHARA_ROTATION);
            Vector3 f = Vector3.Transform(Vector3.UnitZ, q); f.Y = 0;
            if (f.LengthSquared() < 1e-6f) return float.NaN;
            f = Vector3.Normalize(f);
            return MathF.Atan2(Vector3.Dot(Vector3.Cross(_fwd, f), Vector3.UnitY), Vector3.Dot(_fwd, f)) * 180f / MathF.PI;
        }

        private void TraceMovement()
        {
            if (_targetNode == 0) return;
            Vector3 pos = Gfd.NodeWorldPos(_targetNode);
            Vector3 vel = pos - _lastCharPos; vel.Y = 0;
            _lastCharPos = pos;
            if (vel.LengthSquared() < 0.01f || vel.LengthSquared() > 400f) return;
            if (++_traceCounter % 20 != 0) return;
            Vector3 mv = Vector3.Normalize(vel);
            float Ang(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), Vector3.UnitY), Vector3.Dot(a, b)) * 180f / MathF.PI;
            FileLog.Write($"trace: ctl={_controlActive} xiRaw=({_trRawLX},{_trRawLY}) xiOut=({_trOutLX},{_trOutLY}) gamePad=({_trPadLX},{_trPadLY}) " +
                $"stick={Input.LeftStick()} body-vs-fpView={BodyVsView():F0}deg move-vs-fpView={Ang(_fwd, mv):F0}deg move-vs-gameCam={Ang(_f3, mv):F0}deg fpView-vs-gameCam={Ang(_f3, _fwd):F0}deg xiAge={_frame - _xiRemapFrame}", false);
        }

        // ------------------------------------------------------------------ clip plane

        private void ApplyNearClip(nint cam, Config cfg, float t)
        {
            if (cfg.NearClip <= 0f) { RestoreNearClip(); return; }
            if (!Gfd.Readable(cam + Gfd.CAMERA_NEAR, 0x18)) return;
            float* near = (float*)(cam + Gfd.CAMERA_NEAR);
            if (_nearCam != cam || _savedNear < 0)
            {
                RestoreNearClip();
                _nearCam = cam;
                _savedNear = *near;
            }
            float wanted = _savedNear + (MathF.Min(cfg.NearClip, _savedNear) - _savedNear) * t;
            if (MathF.Abs(*near - wanted) > 0.0001f)
            {
                *near = wanted;
                *(int*)(cam + Gfd.CAMERA_DIRTY) |= 1;
            }
        }

        private void RestoreNearClip()
        {
            if (_nearCam != 0 && _savedNear > 0)
            {
                nint cam = Gfd.CurrentSceneCamera();
                if (cam == _nearCam && Gfd.Readable(cam + Gfd.CAMERA_NEAR, 0x18))
                {
                    *(float*)(cam + Gfd.CAMERA_NEAR) = _savedNear;
                    *(int*)(cam + Gfd.CAMERA_DIRTY) |= 1;
                }
            }
            _nearCam = 0;
            _savedNear = -1;
        }

        // ------------------------------------------------------------------ toggle

        private void PollToggle(Config cfg)
        {
            try { PollBattleProbe(); } catch { }
            if (cfg.StartInFirstPerson && !_autoStartDone) { _wantFirstPerson = true; _autoStartDone = true; _needFacingInit = true; }

            bool focused = Input.GameHasFocus();
            bool pad = focused && Input.IsPadButtonDown(cfg.ControllerToggle);
            bool key = focused && cfg.KeyboardToggle != KeyboardToggleKey.None && Input.IsKeyDown((int)cfg.KeyboardToggle);
            if ((pad && !_prevPadToggle) || (key && !_prevKeyToggle))
            {
                if (_inScene && _wantFirstPerson)
                {
                    // in a scene R3 only hands this scene to the game camera (and back); the chosen mode is kept
                    _sceneGameCamera = !_sceneGameCamera;
                    Log(_sceneGameCamera ? "Scene: game camera" : "Scene: look-around");
                    _prevPadToggle = pad; _prevKeyToggle = key;
                    return;
                }
                _wantFirstPerson = !_wantFirstPerson;
                if (_wantFirstPerson) { _needFacingInit = true; _haveSmoothed = false; }
                Log(_wantFirstPerson ? "First person ON" : "First person OFF");
                if (cfg.VerboseDiagnostics) { DumpMeshes(_wantFirstPerson ? "before-on" : "before-off"); _meshDumpCountdown = 45; }
            }
            _prevPadToggle = pad;
            _prevKeyToggle = key;
        }

        // ------------------------------------------------------------------ diagnostics

        private void LogDiagnostics(nint work, nint cam, float delta)
        {
            Vector3 head = _headNode != 0 ? Gfd.NodeWorldPos(_headNode) : default;
            Vector3 tgt = _targetNode != 0 ? Gfd.NodeWorldPos(_targetNode) : default;
            FileLog.Write($"diag: fp={_wantFirstPerson} blend={_blend:F2} ctl={_controlActive} delta={delta:F4} mode={Gfd.Safe<int>(work + Gfd.FLDCAM_MODE)} flag=0x{Gfd.Safe<uint>(work + Gfd.FLDCAM_FLAG):X} " +
                $"target='{Gfd.NodeName(_targetNode)}' {tgt} head='{_headName}' {head} root='{(_modelRoot != 0 ? Gfd.NodeName(_modelRoot) : "")}' " +
                $"fwd={_fwd} pitch={_pitch * 180 / MathF.PI:F1} f3={_f3} pad=({_padRX:F2},{_padRY:F2}) facing={CharacterFacing()} " +
                $"near={Gfd.Safe<float>(cam + Gfd.CAMERA_NEAR):F2} fovy={Gfd.Safe<float>(cam + Gfd.CAMERA_FOVY):F1} fldDist={Gfd.Safe<float>(work + Gfd.FLDCAM_DISTANCE):F1} bodySet={_bodySetCount} charaQ={(_pcWork != 0 ? Gfd.Safe<Quaternion>(_pcWork + PC_CHARA + CHARA_ROTATION) : default)} nodeQ={Gfd.Safe<Quaternion>(_targetNode != 0 ? _targetNode + 0xB0 : work)} xiRemap={_frame - _xiRemapFrame < 4} eyes={(_eyeL != 0 ? (Gfd.NodeWorldPos(_eyeL) + Gfd.NodeWorldPos(_eyeR)) * 0.5f : default)}", false);
        }

        private static void Log(string s) => FileLog.Write(s);

        public override void ConfigurationUpdated(Config configuration)
        {
            _configuration = configuration;
            _visibility.RestoreAll();
            Log("Configuration updated");
        }

#pragma warning disable CS8618
        public Mod() { }
#pragma warning restore CS8618
    }
}
