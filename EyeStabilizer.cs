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
    /// <summary>
    /// v0.18: removes camera bobbing.
    ///
    /// The first-person eye used to sit directly on Joker's head bone (horizontally) with only a light height filter.
    /// The game animates that bone all the time (breathing / idle sway in dialogue, the walk cycle), so that motion went
    /// straight into the camera ("minor bobbing in certain scenes").
    ///
    /// Now: eye = anchor + smoothed(head - anchor). The anchor is the parent of the skeleton root "Bip01" (the model's
    /// root node), which carries the character's real movement (walking, turning, being placed by a scene) but none of
    /// the bone animation. Real movement is therefore followed 1:1, and only the animated head offset is low-pass
    /// filtered (time constant = config "Head bob smoothing"). Teleports / cuts / model changes reset the filter.
    /// </summary>
    internal sealed class EyeStabilizer
    {
        private nint _anchorFor, _anchor;
        private Vector3 _offset;
        private bool _have;
        private Vector3 _lastAnchor;
        /// <summary>Horizontal speed of the character (units/s) measured on the last Apply.</summary>
        public float Speed;

        /// <summary>Model root above the skeleton: the parent of the "Bip01" ancestor of the head bone.</summary>
        private static nint FindAnchor(nint head)
        {
            nint n = head;
            for (int i = 0; i < 48 && n != 0; i++)
            {
                if (Gfd.NodeName(n) == "Bip01") return Gfd.NodeParent(n);
                n = Gfd.NodeParent(n);
            }
            return 0;
        }

        public void Reset() { _have = false; }

        public Vector3 Apply(nint head, Vector3 rawEye, float dt, float tau)
        {
            if (tau <= 0.001f || head == 0) { _have = false; return rawEye; }
            if (head != _anchorFor) { _anchorFor = head; _anchor = FindAnchor(head); _have = false; }
            if (_anchor == 0 || !Gfd.NodeOk(_anchor)) { _have = false; return rawEye; }
            Vector3 anchor = Gfd.NodeWorldPos(_anchor);
            if (!Gfd.IsFinite(anchor)) { _have = false; return rawEye; }
            // v0.20.15: running / sprinting - the head drops and leans with every stride; a slow vertical filter left the
            // eye behind the head (camera dipping into the head). Fast movement -> the filter follows the head closely.
            Vector3 mv = anchor - _lastAnchor; mv.Y = 0;
            float speed = _have && dt > 0 ? mv.Length() / dt : 0f;
            _lastAnchor = anchor;
            if (speed > 2000f) speed = 0f;
            Speed = speed;                                   // teleport, not running
            float run01 = Math.Clamp((speed - 250f) / 300f, 0f, 1f);        // walking keeps full smoothing; run/sprint follow closely
            tau = tau + (MathF.Min(tau, 0.06f) - tau) * run01;
            Vector3 target = rawEye - anchor;
            // a cut, teleport or pose change bigger than ~60 cm is not "bobbing": jump to it
            if (!_have || Vector3.DistanceSquared(target, _offset) > 60f * 60f) { _offset = target; _have = true; }
            else if (dt > 0)
            {
                // v0.20.7: vertical keeps the full smoothing (bobbing); horizontal follows the head closely, otherwise
                // the eye trails behind when Joker leans into a run and the back of the neck comes into view
                float kv = 1f - MathF.Exp(-dt / tau);
                float kh = 1f - MathF.Exp(-dt / MathF.Min(tau, 0.08f));
                _offset.X += (target.X - _offset.X) * kh;
                _offset.Z += (target.Z - _offset.Z) * kh;
                _offset.Y += (target.Y - _offset.Y) * kv;
            }
            return anchor + _offset;
        }
    }
}
