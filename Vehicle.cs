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

using p5rpc.firstpersoncamera.Configuration;
using System.Numerics;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.19: first person while driving the Mementos car.
    ///
    /// When the car takes over, the field camera's target becomes the car model (no head bone). The car has front and
    /// rear axle nodes ("h_f_tire", "h_b_tire"); from them the mod gets the car's heading and places the eye in the
    /// driver's seat: centred, CarEyeHeight above the axle line, CarEyeBack (fraction of the wheelbase) behind the
    /// front axle. The view turns with the car; the right stick looks around relative to the car's heading.
    ///
    /// The mod never writes anything into the car (no rotation, no visibility changes, no movement changes):
    /// steering stays exactly the game's own.
    /// </summary>
    public unsafe partial class Mod
    {
        private nint _vehTarget, _vehFront, _vehBack;
        private int _vehSearchCooldown;
        private float _vehYaw;        // look direction relative to the car's heading (radians)

        /// <summary>Finds / validates the car's axle nodes under the current field camera target (no head there).</summary>
        private void UpdateVehicleNodes()
        {
            if (_targetNode != _vehTarget) { _vehTarget = _targetNode; _vehFront = 0; _vehBack = 0; _vehSearchCooldown = 0; }
            if (_headNode != 0 || _targetNode == 0) { _vehFront = 0; _vehBack = 0; return; }
            if (_vehFront != 0 && (!Gfd.NodeOk(_vehFront) || !Gfd.NodeOk(_vehBack)
                                   || Gfd.NodeName(_vehFront) != "h_f_tire" || Gfd.NodeName(_vehBack) != "h_b_tire"))
            { _vehFront = 0; _vehBack = 0; }
            if (_vehFront != 0 || _vehSearchCooldown-- > 0) return;
            _vehSearchCooldown = 120;
            nint f = 0, b = 0;
            Gfd.WalkNodes(_targetNode, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (name == "h_f_tire") f = n;
                else if (name == "h_b_tire") b = n;
                return f != 0 && b != 0 ? Gfd.Walk.Stop : Gfd.Walk.Continue;
            }, 4000);
            if (f != 0 && b != 0)
            {
                _vehFront = f; _vehBack = b;
                Log($"Vehicle detected (Mementos car): axles 0x{f:X} / 0x{b:X} - first person view over the bonnet");
                LogVehicleLayout(f, b);
            }
        }

        /// <summary>Debug: every node of the car in car space (forward from the front axle, up, right) to place the camera.</summary>
        private void LogVehicleLayout(nint f, nint b)
        {
            if (!_configuration.DebugLog || _vehLayoutLogged == _targetNode) return;
            _vehLayoutLogged = _targetNode;
            Vector3 pf = Gfd.NodeWorldPos(f), pb = Gfd.NodeWorldPos(b);
            Vector3 fw = pf - pb; fw.Y = 0;
            if (fw.LengthSquared() < 1f) return;
            fw = Vector3.Normalize(fw);
            Vector3 rt = Vector3.Normalize(Vector3.Cross(fw, Vector3.UnitY));
            var sb = new System.Text.StringBuilder($"Car layout (wheelbase {Vector3.Distance(pf, pb):F0}; fwd/up/right from front axle):");
            int count = 0;
            Gfd.WalkNodes(_targetNode, (n, d) =>
            {
                string name = Gfd.NodeName(n);
                if (name.Length == 0 || count++ > 80) return Gfd.Walk.Continue;
                Vector3 v = Gfd.NodeWorldPos(n) - pf;
                sb.Append($" {name}({Vector3.Dot(v, fw):F0},{v.Y:F0},{Vector3.Dot(v, rt):F0})");
                return Gfd.Walk.Continue;
            }, 4000);
            Log(sb.ToString());
        }
        private nint _vehLayoutLogged;

        /// <summary>Horizontal heading of the car (rear axle -> front axle).</summary>
        private bool VehicleForward(out Vector3 fwd)
        {
            fwd = default;
            if (_vehFront == 0 || !Gfd.NodeOk(_vehFront) || !Gfd.NodeOk(_vehBack)) return false;
            Vector3 d = Gfd.NodeWorldPos(_vehFront) - Gfd.NodeWorldPos(_vehBack);
            d.Y = 0;
            if (d.LengthSquared() < 1f || !Gfd.IsFinite(d)) return false;
            fwd = Vector3.Normalize(d);
            return true;
        }

        private bool VehicleEye(Config cfg, out Vector3 eye)
        {
            eye = default;
            if (_vehFront == 0 || !Gfd.NodeOk(_vehFront) || !Gfd.NodeOk(_vehBack)) return false;
            Vector3 f = Gfd.NodeWorldPos(_vehFront), b = Gfd.NodeWorldPos(_vehBack);
            // v0.20.13: car space from the logged layout (front axle origin; windscreen frame ~-10, headlight eyes ~+70)
            Vector3 fw = f - b; fw.Y = 0;
            if (fw.LengthSquared() < 1f) return false;
            fw = Vector3.Normalize(fw);
            Vector3 rt = Vector3.Normalize(Vector3.Cross(fw, Vector3.UnitY));   // +: the car's right (h_r_eye side)
            eye = f + fw * cfg.CarCameraForward + Vector3.UnitY * cfg.CarCamUp + rt * cfg.CarCamSide;
            return Gfd.IsFinite(eye) && eye != Vector3.Zero;
        }

        private static Vector3 RotateYaw(Vector3 v, float yaw)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            // same handedness as the look code: positive yaw turns towards cross(fwd, up)
            Vector3 r = Vector3.Normalize(Vector3.Cross(v, Vector3.UnitY));
            return Vector3.Normalize(v * c + r * s);
        }

        private static float SignedYaw(Vector3 from, Vector3 to)
        {
            Vector3 r = Vector3.Cross(from, Vector3.UnitY);
            return MathF.Atan2(Vector3.Dot(to, r), Vector3.Dot(to, from));
        }
    }
}
