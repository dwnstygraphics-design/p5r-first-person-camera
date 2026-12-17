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
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using p5rpc.firstpersoncamera.Configuration;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// Camera state management outside normal gameplay.
    ///
    /// States:
    ///   Gameplay     - first person with movement (Mod.AfterFieldCamera writes the view, unchanged pipeline)
    ///   LookOnly     - scripted dialogue / events / no player control: view from Joker's eyes, right stick looks around,
    ///                  body and movement untouched, the scene's own camera logic keeps running underneath
    ///   GameCamera   - cinematics (Joker not near the event camera), transitions/loading, or the player pressed R3
    ///                  during this scene
    ///   ThirdPerson  - the player chose third person
    ///
    /// LookOnly uses the engine's per-scene view callback (gfdScene + 0x1A0, called from the scene render at
    /// 0x140186DF5): the engine saves the view, calls the callback, renders, then restores the original view. So the
    /// first-person view only affects what is drawn and never feeds back into event or field camera logic.
    /// </summary>
    public unsafe partial class Mod
    {
        private static Mod? s_instance;

        private long _lastEventTicks = -100000, _lastPcMoveTicks = -100000, _gameplayWroteTicks = -100000, _fldCamTicks = -100000;
        private long _lookActiveTicks = -100000, _lastViewTicks, _lastViewTs;
        private bool _lookActive;               // look-only currently drawing
        private float _lookBlend;
        private bool _inScene => Environment.TickCount64 - _lastEventTicks < 150;   // an event is running
        private bool _fldLocked;                // field camera locked by script without an event (door / area transitions)
        private bool _sceneGameCamera;          // R3 pressed during this scene: game camera until gameplay resumes

        // character used while looking around (gameplay head if valid, otherwise found in the scene graph)
        private nint _lookHead, _lookEyeL, _lookEyeR, _lookRoot;
        private string _lookHeadName = "";
        private long _lookSearchTicks;
        private nint _lastLoggedSceneHead;
        private bool _lookHaveSmoothed;
        // per scene: the game's own view callback (if any) that we chain to
        private static readonly nint[] s_slotScene = new nint[4];
        private static readonly nint[] s_slotChained = new nint[4];


        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void ViewCallback(nint scene, Matrix4x4* view, nint userdata)
        {
            // first the game's own callback for this scene (camera sway etc.), then first person on top
            for (int i = 0; i < s_slotScene.Length; i++)
            {
                if (s_slotScene[i] != scene) continue;
                nint chained = s_slotChained[i];
                if (chained != 0) ((delegate* unmanaged[Cdecl]<nint, Matrix4x4*, nint, void>)chained)(scene, view, userdata);
                break;
            }
            try { s_instance?.OnView(scene, view); } catch { }
            try { s_instance?.UpdateBubble(scene, *view); } catch { }
            try { s_instance?.UpdateBattleUi(scene, *view); } catch { }
        }

        /// <summary>
        /// Installs the view callback on both GFD scenes. The game sets its own callback on the main scene (camera sway,
        /// 0x14139B100) and may set it again after loads, so whatever is installed is chained, never replaced.
        /// Called every frame from several hooks.
        /// </summary>
        private void EnsureViewCallback()
        {
            s_instance ??= this;
            delegate* unmanaged[Cdecl]<nint, Matrix4x4*, nint, void> cb = &ViewCallback;
            for (int i = 0; i < 2; i++)
            {
                nint scene = Gfd.Scene(i);
                if (scene == 0 || !Gfd.Readable(scene + Gfd.SCENE_VIEW_CB, 16)) continue;
                nint cur = *(nint*)(scene + Gfd.SCENE_VIEW_CB);
                if (cur == (nint)cb) continue;

                int slot = Array.IndexOf(s_slotScene, scene);
                if (slot < 0) { slot = Array.IndexOf(s_slotScene, (nint)0); if (slot < 0) slot = i; }
                s_slotChained[slot] = cur;          // 0 or the game's callback (its userdata at +0x1A8 is left untouched)
                s_slotScene[slot] = scene;
                *(nint*)(scene + Gfd.SCENE_VIEW_CB) = (nint)cb;
                Log(cur != 0 ? $"View callback installed on scene {i} (0x{scene:X}), chained to game callback 0x{cur:X}"
                             : $"View callback installed on scene {i} (0x{scene:X})");
            }
        }

        private void OnView(nint scene, Matrix4x4* view)
        {
            // only the main 3D scene camera
            nint cam = *(nint*)(scene + Gfd.SCENE_CAMERA);
            if (cam == 0 || view != (Matrix4x4*)(cam + Gfd.CAMERA_VIEW)) return;
            // v0.14 bug: the scene was also required to match the game's *update* frame index (graphics+0xB74). GFD
            // renders one scene buffer while it updates the other, so every other frame was skipped -> the view flipped
            // between first and third person each frame (classroom, dialogue, held transitions). Both slots are the
            // main 3D scene (the callback is only installed on slots 0 and 1), so every call is drawn.

            var cfg = _configuration;
            long now = Environment.TickCount64;
            long ts = System.Diagnostics.Stopwatch.GetTimestamp();
            // precise frame time (TickCount64 has ~16 ms resolution); a second render in the same frame advances nothing
            float dt = Math.Clamp((ts - _lastViewTs) / (float)System.Diagnostics.Stopwatch.Frequency, 0f, 0.1f);
            _lastViewTs = ts;
            _lastViewTicks = now;

            // while the field camera runs, its hook drives input + state; otherwise (events, loading) we do it here
            bool fldRunning = now - _fldCamTicks < 150;
            if (!fldRunning) { Input.Update(); PollToggle(cfg); }
            var st = EvaluateState();
            MaintainVisibility(fromRender: true);
            try
            {
                bool lookSt = st == CamState.SceneLook || st == CamState.Battle || (st == CamState.Transition && cfg.HoldFirstPersonInTransitions);
                bool fpNow = ((st == CamState.Gameplay || st == CamState.Vehicle) && _blend > 0.5f) || (lookSt && _lookBlend > 0.5f);
                s_fpUi = fpNow;
                RefreshUi2DConfig();
            }
            catch (Exception e) { Log("UI error: " + e.Message); }

            // the field camera hook computed first person this frame (gameplay, car, blending out): draw it here
            bool lookStateNow = st == CamState.SceneLook || st == CamState.Battle || (st == CamState.Transition && cfg.HoldFirstPersonInTransitions);
            if (!lookStateNow && now - _fpViewTicks < 100) { *view = _fpView; _lookBlend = 0f; _lookActive = false; return; }
            if (st == CamState.Gameplay || st == CamState.Vehicle) { _lookBlend = 0f; _lookActive = false; return; }

            float step = cfg.BlendTime <= 0.01f ? 1f : dt / cfg.BlendTime;
            bool want = st == CamState.SceneLook || st == CamState.Battle || (st == CamState.Transition && cfg.HoldFirstPersonInTransitions);
            _lookBlend = want ? MathF.Min(1f, _lookBlend + step) : MathF.Max(0f, _lookBlend - step);
            _lookActive = _lookBlend > 0f;
            if (!_lookActive) return;

            if (!TryGetLookEye(out Vector3 eyeBase, allowSceneSearch: st == CamState.SceneLook || st == CamState.Battle))
            {
                if (_lookBlend > 0.5f && _headNode != 0 && st == CamState.Transition)
                    Log($"First person handed to the game camera in {st}: head valid={NodeValid(_headNode, _headName)} eyes={Gfd.Readable(_eyeL, 0x60) && Gfd.Readable(_eyeR, 0x60)} inScene={NodeInScene(_headNode)}");
                _lookBlend = 0f; _lookActive = false; return;
            }
            _lookActiveTicks = now;

            Matrix4x4 gameView = *view;
            if (!Matrix4x4.Invert(gameView, out var gameWorld)) return;
            Vector3 gameEye = gameWorld.Translation;
            Vector3 gameFwd = Vector3.Normalize(-new Vector3(gameWorld.M31, gameWorld.M32, gameWorld.M33));

            // v0.20.18: a new scene / room loads its own Joker model while first person is held: re-aim at once
            if (_lookHead != _facingInitHead) { _facingInitHead = _lookHead; _needFacingInit = true; }
            if (_needFacingInit)
            {
                // entering from a game camera / new scene: look where Joker's head looks (eyes in front of the head bone),
                // so first person starts out facing what the character is looking at
                _needFacingInit = false;
                _fwd = LookHeadFacing() ?? LookCharacterFacing() ?? Flat(gameFwd);
                _sceneCenter = _fwd;
                _pitch = 0;
            }

            // ---- look input (body is NOT turned, Joker cannot move) ----
            const float deg = MathF.PI / 180f;
            float lookX = 0, lookY = 0;
            if ((st == CamState.SceneLook || st == CamState.Battle) && Input.GameHasFocus())
            {
                lookX = Input.RightStickX(); lookY = Input.RightStickY();
                if (cfg.KeyboardLook)
                {
                    if (Input.IsKeyDown(0x21) || Input.IsKeyDown(0x26)) lookY += 1f;
                    if (Input.IsKeyDown(0x22) || Input.IsKeyDown(0x28)) lookY -= 1f;
                    if (Input.IsKeyDown(0x25)) lookX -= 1f;
                    if (Input.IsKeyDown(0x27)) lookX += 1f;
                }
                lookX = Math.Clamp(lookX, -1f, 1f); lookY = Math.Clamp(lookY, -1f, 1f);
            }
            if (cfg.InvertY) lookY = -lookY;
            float yawDelta = lookX * cfg.YawSpeed * dt * deg;
            if (yawDelta != 0)
            {
                Vector3 r = Vector3.Normalize(Vector3.Cross(_fwd, Vector3.UnitY));
                _fwd = Vector3.Normalize(_fwd * MathF.Cos(yawDelta) + r * MathF.Sin(yawDelta));
            }
            // v0.20.42: battle - turn to the selected target when it changes (like the vanilla battle camera)
            if (st == CamState.Battle) { try { BattleAim(gameView, scene, dt); } catch (Exception e) { Log("battle aim: " + e.Message); } }
            else _haveBattleGameView = false;
            // v0.20.15: head limits in scenes - left/right around the way Joker faces, same up/down limits as walking
            float sLim = cfg.SceneYawLimit * deg;
            if (sLim > 0f && sLim < MathF.PI)
            {
                Vector3? face = LookCharacterFacing();
                if (face.HasValue) _sceneCenter = face.Value;
                else if (_sceneCenter == Vector3.Zero) _sceneCenter = _fwd;
                float off = SignedYaw(_sceneCenter, _fwd);
                if (MathF.Abs(off) > sLim) _fwd = RotateYaw(_sceneCenter, MathF.Sign(off) * sLim);
            }
            float upLim = Math.Clamp(cfg.LookUpMax, 1f, 89f) * deg, downLim = Math.Clamp(cfg.LookDownMax, 1f, 89f) * deg;
            _pitch = Math.Clamp(_pitch + lookY * cfg.PitchSpeed * dt * deg, -downLim, upLim);

            if (!_lookHaveSmoothed) { _stabLook.Reset(); _lookHaveSmoothed = true; }
            eyeBase = _stabLook.Apply(_lookHead, eyeBase, dt, cfg.HeadBobSmoothing);

            Vector3 eyeFp = eyeBase + _fwd * cfg.CameraAhead;
            Vector3 dirFp = _fwd * MathF.Cos(_pitch) + Vector3.UnitY * MathF.Sin(_pitch);
            float t = _lookBlend * _lookBlend * (3f - 2f * _lookBlend);
            Vector3 eye = Vector3.Lerp(gameEye, eyeFp, t);
            Vector3 dir = Vector3.Normalize(Vector3.Lerp(gameFwd, dirFp, t));
            if (!Gfd.IsFinite(eye) || !Gfd.IsFinite(dir)) return;
            *view = Matrix4x4.CreateLookAt(eye, eye + dir, Vector3.UnitY); // the engine restores the game's view after rendering

            if (want && t > 0.5f && _lookRoot != 0) { _visibility.Apply(_lookRoot, cfg.KeepBodyVisible, cfg.HideHead, IsAttachedModel); SetFirstPersonMesh(_lookHead); }
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.Y = 0;
            return v.LengthSquared() < 1e-6f ? -Vector3.UnitZ : Vector3.Normalize(v);
        }

        private bool NodeValid(nint node, string name) => node != 0 && Gfd.Readable(node, 0x120) && Gfd.NodeName(node) == name;

        /// <summary>Hierarchy root of GFD scene slot i (0 or 1).</summary>
        private static nint Hierarchy(int i)
        {
            nint scene = Gfd.Scene(i);
            if (scene == 0 || !Gfd.Readable(scene + Gfd.SCENE_HIERARCHY, 8)) return 0;
            return *(nint*)(scene + Gfd.SCENE_HIERARCHY);
        }

        /// <summary>
        /// True if the node is part of the scene being rendered. v0.12 bug: after a map change the previous map's head
        /// pointer was still readable with the right name, so "Joker" was placed where the old room had been.
        /// </summary>
        /// <remarks>v0.13 bug: GFD alternates between two scene slots; the check only accepted the slot that was
        /// current at that instant, so Joker found in one slot was rejected on the next frame and look-around never
        /// rendered. Both slots are live scenes; nodes from a previous map are in neither.</remarks>
        /// <summary>
        /// True if the node belongs to a model that is attached to a live scene: walking up from the node reaches a top
        /// node that is listed in the CURRENT child list of a scene root (v0.18.5: the upward walk alone also accepted
        /// freed models, whose stale memory still holds intact parent pointers).
        /// </summary>
        private static bool NodeInScene(nint node)
        {
            nint h0 = Hierarchy(0), h1 = Hierarchy(1);
            nint n = node, root = 0, top = 0;
            for (int i = 0; i < 128 && n != 0; i++)
            {
                if (!Gfd.Readable(n, 0x20)) return false;
                nint p = Gfd.NodeParent(n);
                if (p != 0 && (p == h0 || p == h1)) { root = p; top = n; break; }
                n = p;
            }
            if (root == 0) return false;
            nint c = Gfd.NodeOk(root) ? *(nint*)(root + Gfd.NODE_CHILD) : 0;
            for (int i = 0; c != 0 && i < 8192 && Gfd.NodeOk(c); i++, c = *(nint*)(c + Gfd.NODE_NEXT))
                if (c == top) return true;
            return false;
        }

        /// <summary>Eye position of Joker in the scene being rendered (validated every frame, re-found after loads).</summary>
        private bool TryGetLookEye(out Vector3 pos) => TryGetLookEye(out pos, allowSceneSearch: true);

        /// <param name="allowSceneSearch">false = only the field (gameplay) Joker; used to hold first person through
        /// transitions, so a battle or other scene loaded meanwhile can never get first person forced onto it.</param>
        private bool TryGetLookEye(out Vector3 pos, bool allowSceneSearch)
        {
            pos = default;
            bool ok(nint head, nint l, nint r, string name) =>
                NodeValid(head, name) && Gfd.Readable(l, 0x60) && Gfd.Readable(r, 0x60) && NodeInScene(head);

            // v0.20.19: a scene can hide the field Joker (or one of its own Joker models) and show another one somewhere
            // else; the hidden model stays valid in the scene graph, so the camera stayed at the old spot. Only a model
            // that is actually shown (node visibility != 0 up the chain) is used.
            if (_headNode != 0 && _eyeL != 0 && _eyeR != 0 && ok(_headNode, _eyeL, _eyeR, _headName) && ChainVisible(FaceMeshOf(_targetNode)))
            {
                // 1) the gameplay character (same head the gameplay camera uses)
                _lookHead = _headNode; _lookEyeL = _eyeL; _lookEyeR = _eyeR; _lookRoot = _targetNode; _lookHeadName = _headName; _lookMesh = FaceMeshOf(_targetNode);
            }
            else if (!allowSceneSearch) return false;
            else
            {
                bool valid = _lookHead != 0 && ok(_lookHead, _lookEyeL, _lookEyeR, _lookHeadName);
                if (!valid || !ChainVisible(_lookMesh))
                {
                    // 2) events load their own models: search the scene graph (at most 2-4x per second); a model that
                    // merely got hidden is kept until the shown one is found
                    long now = Environment.TickCount64;
                    if (now - _lookSearchTicks >= (valid ? 250 : 500))
                    {
                        _lookSearchTicks = now;
                        if (!valid) _lookHead = 0;
                        if (!FindSceneCharacter() && !valid) return false;
                    }
                    else if (!valid) return false;
                }
            }
            Vector3 eyes = (Gfd.NodeWorldPos(_lookEyeL) + Gfd.NodeWorldPos(_lookEyeR)) * 0.5f;
            Vector3 head = Gfd.NodeWorldPos(_lookHead);
            pos = new Vector3(head.X, eyes.Y + _configuration.EyeOffsetFromEyes, head.Z);
            return Gfd.IsFinite(pos) && pos != Vector3.Zero;
        }

        /// <summary>Finds the player model (mesh nodes named PlayerModelPrefix*, e.g. c0001_face01_low) in the current scene.</summary>
        private bool FindSceneCharacter()
        {
            string prefix = _configuration.PlayerModelPrefix;
            nint meshNode = 0, hierarchy = 0;
            for (int slot = 0; slot < 2 && meshNode == 0; slot++)
            {
                nint h = Hierarchy(slot);
                if (h == 0 || !Gfd.Readable(h, 0x120)) continue;
                nint firstAny = 0;
                Gfd.WalkNodes(h, (n, d) =>
                {
                    string name = Gfd.NodeName(n);
                    if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Contains("face", StringComparison.OrdinalIgnoreCase))
                    {
                        if (firstAny == 0) firstAny = n;
                        if (ChainVisible(n)) { meshNode = n; return Gfd.Walk.Stop; }   // v0.20.19: the shown Joker
                    }
                    return Gfd.Walk.Continue;
                }, 40000);
                if (meshNode == 0) meshNode = firstAny;
                if (meshNode != 0) hierarchy = h;
            }
            if (meshNode == 0) return false;

            // the mesh nodes sit under the model's "root"; search its subtree for the head (skipping attached models)
            nint root = Gfd.NodeParent(meshNode);
            nint head = 0, eyeL = 0, eyeR = 0;
            Gfd.WalkNodes(root, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (IsAttachedModel(name, d + 2)) return Gfd.Walk.SkipChildren;
                if (name == "Bip01 Head" && head == 0) head = n;
                string l = name.ToLowerInvariant();
                if (l.Contains("eye00")) { if (l.Contains(" r ") && eyeR == 0) eyeR = n; else if (l.Contains(" l ") && eyeL == 0) eyeL = n; }
                return Gfd.Walk.Continue;
            }, 6000);
            if (head == 0 || eyeL == 0 || eyeR == 0) return false;
            _lookHead = head; _lookEyeL = eyeL; _lookEyeR = eyeR; _lookHeadName = "Bip01 Head"; _lookMesh = meshNode;
            // geometry root: the model's top node (RootNode's parent chain up to just below the scene hierarchy)
            nint top = root;
            for (int i = 0; i < 8; i++) { nint p = Gfd.NodeParent(top); if (p == 0 || p == hierarchy) break; top = p; }
            _lookRoot = top;
            if (head != _lastLoggedSceneHead) { Log($"Scene character found: '{Gfd.NodeName(meshNode)}' head 0x{head:X}"); _lastLoggedSceneHead = head; }
            return true;
        }

        private Vector3 _sceneCenter;
        private nint _lookMesh, _faceMeshFor, _faceMesh;

        /// <summary>false if the node or one of its ancestors has visibility 0 (hidden by the scene). Unknown = true.</summary>
        private static bool ChainVisible(nint n)
        {
            for (int i = 0; i < 40 && n != 0; i++)
            {
                if (!Gfd.Readable(n, Gfd.NODE_VISIBILITY + 4)) return true;
                if (*(float*)(n + Gfd.NODE_VISIBILITY) == 0f) return false;
                n = Gfd.NodeParent(n);
            }
            return true;
        }

        /// <summary>The player's face mesh node under a model root (cached per root).</summary>
        private nint FaceMeshOf(nint root)
        {
            if (root == 0) return 0;
            if (root == _faceMeshFor && (_faceMesh == 0 || Gfd.NodeOk(_faceMesh))) return _faceMesh;
            _faceMeshFor = root; _faceMesh = 0;
            string prefix = _configuration.PlayerModelPrefix;
            nint found = 0;
            Gfd.WalkNodes(root, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Contains("face", StringComparison.OrdinalIgnoreCase)) { found = n; return Gfd.Walk.Stop; }
                return Gfd.Walk.Continue;
            }, 4000);
            _faceMesh = found;
            return found;
        }
        private nint _facingInitHead;
        /// <summary>Where the character's head looks: from the head bone to the point between the eyes (flat).</summary>
        private Vector3? LookHeadFacing()
        {
            if (_lookHead == 0 || !Gfd.NodeOk(_lookHead) || !Gfd.NodeOk(_lookEyeL) || !Gfd.NodeOk(_lookEyeR)) return null;
            Vector3 d = (Gfd.NodeWorldPos(_lookEyeL) + Gfd.NodeWorldPos(_lookEyeR)) * 0.5f - Gfd.NodeWorldPos(_lookHead);
            d.Y = 0;
            if (d.LengthSquared() < 1f || !Gfd.IsFinite(d)) return null;
            return Vector3.Normalize(d);
        }
        private Vector3? LookCharacterFacing()
        {
            nint n = _lookRoot;
            if (n == 0 || !Gfd.Readable(n, 0x60)) return null;
            var m = Gfd.NodeWorld(n);
            Vector3 z = new(m.M31, 0, m.M33);
            if (_configuration.CharacterFacesNegativeZ) z = -z;
            if (z.LengthSquared() < 1e-6f || !Gfd.IsFinite(z)) return null;
            return Vector3.Normalize(z);
        }
    }
}
