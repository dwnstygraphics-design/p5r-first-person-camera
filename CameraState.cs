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

namespace p5rpc.firstpersoncamera
{
    public enum CamState { ThirdPerson, Gameplay, SceneLook, GameCamera, Transition, Vehicle, Battle }

    /// <summary>
    /// One state machine for the whole mod, evaluated once per frame (from the field camera hook while it runs,
    /// otherwise from the render view callback).
    ///
    /// v0.11/v0.12 problem: several hooks decided independently, every frame, from raw signals that toggle on and
    /// off during door transitions (player control, camera lock, event task), so the camera switched modes several
    /// times per second. Now a raw state is computed from those signals and only becomes the active state after it
    /// has been observed continuously for a confirmation time. A hook missing a frame cannot change the state.
    /// </summary>
    public unsafe partial class Mod
    {
        private CamState _state = CamState.ThirdPerson, _candidate = CamState.ThirdPerson;
        private long _candidateSince, _lastEvalTicks;
        private string _candidateReason = "", _stateReason = "";
        private long _lastInEventTicks = -100000;

        // per-frame result of "is Joker in the scene that is being rendered" (used by look-around)
        private bool _jokerInScene, _jokerInBattle;

        private static int ConfirmMs(CamState s) => s switch
        {
            CamState.ThirdPerson => 0,      // explicit player choice: immediate
            CamState.Transition => 120,     // leave first person quickly but not on a one-frame glitch
            CamState.Gameplay => 350,       // come back only once the new room is really playable
            CamState.SceneLook => 400,      // only for scenes that actually last
            CamState.Vehicle => 350,        // Mementos car: once it really is the camera target
            CamState.Battle => 300,         // default battle camera (between attack cinematics)
            _ => 400,                       // GameCamera
        };

        /// <summary>Computes the raw state from the current game signals.</summary>
        private CamState RawState(long now, out string reason)
        {
            var cfg = _configuration;
            if (!_wantFirstPerson) { reason = "third person chosen"; return CamState.ThirdPerson; }

            bool inEvent = now - _lastEventTicks < 150;
            bool fldRunning = now - _fldCamTicks < 150;
            if (inEvent) _lastInEventTicks = now;

            if (inEvent)
            {
                if (_sceneGameCamera) { reason = "R3 pressed in this scene"; return CamState.GameCamera; }
                if (!cfg.LookAroundInScenes) { reason = "look-around in scenes disabled"; return CamState.GameCamera; }
                if (!_jokerInScene) { reason = "Joker not in this scene (cinematic)"; return CamState.GameCamera; }
                reason = "event"; return CamState.SceneLook;
            }
            if (fldRunning && !_fldLocked && _headNode != 0)
            {
                reason = now - _lastPcMoveTicks < 150 ? "player in control" : "field, player not in control";
                return CamState.Gameplay;
            }
            // v0.19: Mementos car (field camera targets a model with axles and no head)
            if (fldRunning && !_fldLocked && _headNode == 0 && _vehFront != 0 && cfg.FirstPersonInVehicle)
            {
                reason = "driving (Mementos car)"; return CamState.Vehicle;
            }
            // v0.19: battle - only while the default battle camera runs; attack/skill/All-Out cameras keep the game camera
            if (!fldRunning && now - _btlUsuallyTicks < 150 && cfg.FirstPersonInBattle)
            {
                if (_jokerInBattle) { reason = "battle (default battle camera)"; return CamState.Battle; }
                reason = "battle, Joker's model not found"; return CamState.Transition;
            }
            reason = !fldRunning ? "no field camera (loading / transition)" : _fldLocked ? "field camera locked (transition)" : "character not ready";
            return CamState.Transition;
        }

        /// <summary>Evaluates the state machine (at most once per ~5 ms).</summary>
        private CamState EvaluateState()
        {
            long now = Environment.TickCount64;
            if (now - _lastEvalTicks < 5) return _state;
            _lastEvalTicks = now;

            // Joker's head is only looked up when it matters (first person chosen and an event running)
            _jokerInScene = _wantFirstPerson && now - _lastEventTicks < 150 && TryGetLookEye(out _);
            _jokerInBattle = _wantFirstPerson && now - _lastEventTicks >= 150 && now - _btlUsuallyTicks < 150 && TryGetLookEye(out _);
            var raw = RawState(now, out string reason);

            // scene R3 override ends with the scene
            if (_sceneGameCamera && now - _lastInEventTicks > 1000) _sceneGameCamera = false;

            if (raw != _candidate) { _candidate = raw; _candidateSince = now; _candidateReason = reason; }
            if (raw != _state && now - _candidateSince >= ConfirmMs(raw))
            {
                var old = _state;
                _state = raw; _stateReason = _candidateReason;
                Log($"Camera state: {old} -> {_state} ({_stateReason})");
                OnStateChanged(old, _state);
            }
            return _state;
        }

        private void OnStateChanged(CamState from, CamState to)
        {
            bool hold = _configuration.HoldFirstPersonInTransitions;
            bool fpView(CamState s) => s == CamState.Gameplay || s == CamState.SceneLook || s == CamState.Battle || s == CamState.Vehicle || (hold && s == CamState.Transition);
            // hand-off between the first-person renderers (field camera hook <-> render callback) keeps the view continuous
            // field-hook renderers: Gameplay, Vehicle - render-callback renderers: SceneLook, Battle, held Transition
            bool byField(CamState s) => s == CamState.Gameplay || s == CamState.Vehicle;
            if (byField(from) && !byField(to) && fpView(to)) _lookBlend = MathF.Max(_lookBlend, _blend);
            if (byField(to) && fpView(from) && !byField(from)) _blend = MathF.Max(_blend, _lookBlend);
            // getting into / out of the car: look the way the car (or Joker) faces
            if (to == CamState.Vehicle || from == CamState.Vehicle) _needFacingInit = true;
            if (to == CamState.Vehicle) _vehicleSinceTicks = Environment.TickCount64;
            // entering first person from a game camera: face the way Joker faces
            if (fpView(to) && !fpView(from)) { _needFacingInit = true; _haveSmoothed = false; _lookHaveSmoothed = false; }
            if (!fpView(to)) _visibility.RestoreAll();
            if (to == CamState.ThirdPerson || to == CamState.Transition) _sceneGameCamera = false;
        }

        /// <summary>Called every frame from the hooks: anything not drawing first person must not keep visibility changes.</summary>
        private void MaintainVisibility(bool fromRender)
        {
            bool lookState = _state == CamState.SceneLook || _state == CamState.Battle || (_state == CamState.Transition && _configuration.HoldFirstPersonInTransitions);
            bool drawing = (_state == CamState.Gameplay && _blend > 0.5f) || (lookState && _lookBlend > 0.5f);
            // v0.20: no camera-proximity fade on any model while first person is drawing (incl. the car)
            var c = _configuration;
            bool fpOnScreen = drawing || (_state == CamState.Vehicle && _blend > 0.5f);
            bool sceneLike = _state == CamState.SceneLook || _state == CamState.Battle;
            s_noFadeAll = c.NoFadeUpClose && fpOnScreen && (!sceneLike || c.NoFadeInScenes);
            if (!drawing)
            {
                s_fpMesh = 0;   // the model fade bypass only applies while first person is drawing
                _visibility.RestoreAll();
                // Room changes copy Joker's model; copies made while first person was active are repaired here.
                // v0.16 crash: the whole scene graph of both buffers was walked every 0.75 s (partly from the render
                // callback) while the game added/removed objects. Now only Joker's own model is scanned, from the
                // same place that already reads it every frame.
                bool force = _state != _lastRepairState;
                if (!fromRender)
                {
                    // field camera hook (game update): the gameplay Joker, validated every frame by UpdateCharacterNodes
                    if (_targetNode != 0 && _headNode != 0 && Gfd.Readable(_targetNode, 0x120)) _visibility.RepairCopies(_targetNode, force);
                }
                else if (_inScene && _lookRoot != 0 && _lookHead != 0 && NodeValid(_lookHead, _lookHeadName) && NodeInScene(_lookHead))
                {
                    // events: the scene's Joker found by look-around (render callback already reads this model every frame)
                    _visibility.RepairCopies(_lookRoot, force);
                }
            }
            if (!s_noFadeAll && s_fpMesh == 0) ReleaseForcedMaterials();
            else if (_configuration.DebugLog) ReportForcedMaterials();
            _lastRepairState = _state;
        }
        private CamState _lastRepairState;
    }
}
