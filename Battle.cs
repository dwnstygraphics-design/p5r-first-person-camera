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

using Reloaded.Hooks.Definitions;
using Reloaded.Hooks.Definitions.X64;
using Reloaded.Memory.SigScan.ReloadedII.Interfaces;

namespace p5rpc.firstpersoncamera
{
    /// <summary>
    /// v0.19: first person in battle.
    ///
    /// Battles have no field camera. The battle's default camera (btl::camera::Usually, used while choosing commands /
    /// between actions) is a separate camera class from the attack, skill, Persona and All-Out Attack cameras. The mod
    /// hooks Usually::update (the same function P5R Freecam hooks) only to know WHEN it is the active camera; it never
    /// changes what it does. While it runs, the render callback draws first person from the eyes of Joker's battle
    /// model (found in the battle scene like in dialogue scenes), starting in the direction Joker faces (towards the
    /// enemies); the right stick looks around. Attack / skill / All-Out cinematics keep the game's camera.
    /// </summary>
    public unsafe partial class Mod
    {
        [Function(CallingConventions.Microsoft)]
        public delegate void BtlCameraUpdateFn(nint self, nint pkg, float delta);
        private IHook<BtlCameraUpdateFn>? _btlUsuallyHook;
        private long _btlUsuallyTicks = -100000;

        private void InstallBattleHook(IStartupScanner scanner, nint baseAddr)
        {
            // btl::camera::Usually::update (vtable "Usually@camera@btl@@" slot 2)
            scanner.AddMainModuleScan("40 55 53 57 41 54 48 8D 6C 24 ?? 48 81 EC 88 00 00 00 45 33 E4 0F 29 74 24 ?? 44 89 65 ?? 0F 28 F2 8B 41 38", res =>
            {
                if (!res.Found) { Log("Battle camera (Usually::update) not found - no first person in battle"); return; }
                _btlUsuallyHook = _hooks!.CreateHook<BtlCameraUpdateFn>(BtlUsuallyUpdate, baseAddr + res.Offset).Activate();
                Log($"Hooked battle camera Usually::update @ 0x{baseAddr + res.Offset:X}");
            });
        }

        private void BtlUsuallyUpdate(nint self, nint pkg, float delta)
        {
            _btlUsuallyHook!.OriginalFunction(self, pkg, delta);
            _btlUsuallyTicks = Environment.TickCount64;
            try { EnsureViewCallback(); } catch { }
        }
    }
}
