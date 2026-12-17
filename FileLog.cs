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

using Reloaded.Mod.Interfaces;

namespace p5rpc.firstpersoncamera
{
    /// <summary>Writes to the Reloaded console and to fpcam_log.txt in the mod folder.</summary>
    internal static class FileLog
    {
        private static ILogger? _logger;
        private static StreamWriter? _file;
        private static readonly object _lock = new();

        public static void Init(ILogger logger, string modDir)
        {
            _logger = logger;
            try
            {
                _file = new StreamWriter(Path.Combine(modDir, "fpcam_log.txt"), false) { AutoFlush = true };
                _file.WriteLine($"First Person Camera log - {DateTime.Now}");
            }
            catch { _file = null; }
        }

        public static void Write(string s, bool console = true)
        {
            if (console) _logger?.WriteLine("[FirstPersonCamera] " + s);
            lock (_lock)
            {
                try { _file?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); } catch { }
            }
        }
    }
}
