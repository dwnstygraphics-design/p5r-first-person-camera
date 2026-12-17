```
First Person Camera for Persona 5 Royal (BETA) - v0.21.0
Copyright (C) 2026 Dwnsty
Licensed under GPL-3.0-or-later (see LICENSE).

=====================================================================
WHAT IT DOES
=====================================================================
Play Persona 5 Royal in first person: walking around, conversations, cutscenes with Joker,
driving in Mementos and battles (battle UI is still beta). Third person stays vanilla, you can
switch at any time.

Toggle first / third person:   R3 on the controller  or  F6 on the keyboard
Look around:                   right stick  or  mouse
Move:                          left stick   or  WASD

Made with a controller in mind, mouse and keyboard work too.

=====================================================================
REQUIREMENTS
=====================================================================
- Reloaded-II (the Persona mod loader)            https://github.com/Reloaded-Project/Reloaded-II
- OpenGFD (Reloaded-II mod, by Rirurin)           required
- Persona Essentials (Reloaded-II mod)            recommended, part of most P5R setups

P5R Freecam is NOT needed.

=====================================================================
INSTALLATION (Reloaded-II)
=====================================================================
1. Set up Reloaded-II for Persona 5 Royal if you have not already
   (P5R.exe added as an application in Reloaded-II).
2. Install the mod:
   - Drag the downloaded zip onto the Reloaded-II window, or
   - Extract the "p5rpc.firstpersoncamera" folder into  Reloaded-II\Mods\
3. Make sure OpenGFD is installed too (Reloaded-II usually offers to download missing
   dependencies; otherwise get it via "Download Mods" in Reloaded-II).
4. Select Persona 5 Royal in Reloaded-II and tick "First Person Camera (BETA)".
   The required mods are enabled with it.
5. Start the game through Reloaded-II ("Launch Application").

=====================================================================
ADJUSTING THE MOD
=====================================================================
In Reloaded-II: select Persona 5 Royal, right-click "First Person Camera (BETA)" and choose
"Configure Mod" (or select it and press the configure button).

Most settings apply immediately, even while the game is running. Some examples:
- Controls: toggle button/key, look speed, invert Y, mouse look
- Camera: field of view, camera position, look limits, head bob smoothing
- First-person UI: speech bubbles (size, position, side, steadiness, fade),
  portraits (only when the speaker is off screen / always hidden / always shown),
  text box when the speaker is not in view
- First-person battle: command labels next to the target / hidden / vanilla, label position
  and size, turning to the selected target

Your settings are stored in  Reloaded-II\User\Mods\p5rpc.firstpersoncamera\Config.json
Delete that file to go back to the defaults.

=====================================================================
UNINSTALL
=====================================================================
Untick the mod in Reloaded-II, or delete the folder  Reloaded-II\Mods\p5rpc.firstpersoncamera

=====================================================================
KNOWN ISSUES (BETA)
=====================================================================
- Battle UI: the target circle can drift when moving the right stick; turning to the
  selected target is not perfect yet.
- Speech bubbles can occasionally attach to the wrong character in some scenes.
- Characters waiting to walk into a scene can be visible in first person.
- Recording tip: if P5R Freecam is installed, some recorders capture its window instead of
  the game. Disable P5R Freecam while recording.

Feedback and bug reports are very welcome.

=====================================================================
BUILDING FROM SOURCE
=====================================================================
See BUILDING.md (.NET SDK 9, then: dotnet build -c Release).

=====================================================================
CREDITS
=====================================================================
- Rirurin: P5R Freecam (inspiration) and OpenGFD
- Sewer56 and the Reloaded-II project: Reloaded-II and the Reloaded libraries
- See THIRD-PARTY-NOTICES.txt for the bundled libraries and their licenses.

=====================================================================
LICENSE
=====================================================================
This program is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License as published by the Free Software Foundation, either version 3 of the
License, or (at your option) any later version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without
even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU
General Public License for more details.

The full license text is in LICENSE, and at https://www.gnu.org/licenses/gpl-3.0.txt
```
