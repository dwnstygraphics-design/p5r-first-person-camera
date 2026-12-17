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

using System.ComponentModel;
using p5rpc.firstpersoncamera.Template.Configuration;

namespace p5rpc.firstpersoncamera.Configuration
{
    public enum ControllerToggleButton
    {
        R3,
        L3,
        Back,
        None
    }

    /// <summary>Subset of Windows virtual key codes offered as keyboard toggle.</summary>
    public enum KeyboardToggleKey
    {
        None = 0,
        F1 = 0x70, F2 = 0x71, F3 = 0x72, F5 = 0x74, F6 = 0x75, F7 = 0x76, F8 = 0x77,
        F9 = 0x78, F10 = 0x79, F11 = 0x7A,
        V = 0x56, B = 0x42, G = 0x47, H = 0x48, N = 0x4E, Z = 0x5A,
        Insert = 0x2D, Home = 0x24, End = 0x23, PageUp = 0x21, PageDown = 0x22,
        Numpad0 = 0x60, Numpad5 = 0x65
    }

    public class Config : Configurable<Config>
    {
        // ---------------- Controls ----------------
        [Category("Controls")]
        [DisplayName("Controller toggle button")]
        [Description("Controller button that switches between first-person and the normal third-person camera.")]
        [DefaultValue(ControllerToggleButton.R3)]
        public ControllerToggleButton ControllerToggle { get; set; } = ControllerToggleButton.R3;

        [Category("Controls")]
        [DisplayName("Keyboard toggle key")]
        [Description("Keyboard key that switches between first-person and third-person (only while the game window has focus).")]
        [DefaultValue(KeyboardToggleKey.F6)]
        public KeyboardToggleKey KeyboardToggle { get; set; } = KeyboardToggleKey.F6;

        [Category("Controls")]
        [DisplayName("Vertical look sensitivity")]
        [Description("Degrees per second when the right stick is fully pushed up/down. Horizontal look uses the game's own camera rotation (so movement stays camera-relative).")]
        [DefaultValue(120f)]
        public float PitchSpeed { get; set; } = 120f;

        [Category("Controls")]
        [DisplayName("Invert vertical look")]
        [DefaultValue(false)]
        public bool InvertY { get; set; } = false;

        [Category("Controls")]
        [DisplayName("Keyboard look keys")]
        [Description("Use the arrow keys (and Page Up / Page Down) to look around when playing with keyboard.")]
        [DefaultValue(true)]
        public bool KeyboardLook { get; set; } = true;

        [Category("Controls")]
        [DisplayName("Horizontal look speed")]
        [Description("Degrees per second when the right stick is fully pushed left/right.")]
        [DefaultValue(180f)]
        public float YawSpeed { get; set; } = 180f;

        [Category("Controls")]
        [DisplayName("Mouse look")]
        [Description("Look around with the mouse while in first person.")]
        [DefaultValue(true)]
        public bool MouseLook { get; set; } = true;

        [Category("Controls")]
        [DisplayName("Mouse sensitivity")]
        [Description("Degrees per mouse pixel.")]
        [DefaultValue(0.15f)]
        public float MouseSensitivity { get; set; } = 0.15f;

        [Category("Controls")]
        [DisplayName("Turn body with camera")]
        [Description("In first person the character turns with the camera, using the game's own rotation function.")]
        [DefaultValue(true)]
        public bool TurnBodyWithCamera { get; set; } = true;

        [Category("Controls")]
        [DisplayName("Body turn speed")]
        [Description("Degrees per second the body turns to face the view direction when you stop moving / look around. 0 = instant.")]
        [DefaultValue(540f)]
        public float BodyTurnSpeed { get; set; } = 540f;

        [Category("Controls")]
        [DisplayName("Rotate movement input (legacy)")]
        [Description("Off (recommended): the game already moves the character relative to the first-person view. On: the mod additionally rotates the left stick (only needed if movement goes the wrong way).")]
        [DefaultValue(false)]
        public bool RotateMovementInput { get; set; } = false;

        [Category("Controls")]
        [DisplayName("Use game camera rotation (legacy)")]
        [Description("Off (recommended): the mod controls the view direction and rotates the left stick so movement follows the view. On: horizontal look comes from the game's own third-person camera.")]
        [DefaultValue(false)]
        public bool UseGameCameraRotation { get; set; } = false;

        [Category("Controls")]
        [DisplayName("Max look angle (scenes)")]
        [Description("Maximum up/down look angle in degrees while looking around in scenes / battle.")]
        [DefaultValue(80f)]
        public float MaxPitch { get; set; } = 80f;

        [Category("Controls")]
        [DisplayName("Max look up")]
        [Description("How far you can look up in first person (degrees).")]
        [DefaultValue(50f)]
        public float LookUpMax { get; set; } = 50f;

        [Category("Controls")]
        [DisplayName("Max look down")]
        [Description("How far you can look down in first person (degrees).")]
        [DefaultValue(75f)]
        public float LookDownMax { get; set; } = 75f;

        [Category("Controls")]
        [DisplayName("Scenes: head turn limit")]
        [Description("In scenes / dialogue (Joker stands still), how far you can look left/right from the way Joker faces (degrees). 0 = unlimited.")]
        [DefaultValue(110f)]
        public float SceneYawLimit { get; set; } = 110f;

        [Category("Controls")]
        [DisplayName("Walking: head turn limit")]
        [Description("Standing still, the head turns up to this many degrees left/right before the body turns with it (like a real neck). 0 = the body always turns with the view (old behaviour).")]
        [DefaultValue(110f)]
        public float HeadYawLimit { get; set; } = 110f;

        [Category("Controls")]
        [DisplayName("Start in first person")]
        [Description("Automatically enter first-person once field gameplay starts.")]
        [DefaultValue(false)]
        public bool StartInFirstPerson { get; set; } = false;

        // ---------------- Camera ----------------
        [Category("Camera")]
        [DisplayName("Eye offset above eye bones")]
        [Description("Camera height relative to the point between the character's eye bones (game units ~cm).")]
        [DefaultValue(0f)]
        public float EyeOffsetFromEyes { get; set; } = 0f;

        [Category("Camera")]
        [DisplayName("Eye offset above head bone (fallback)")]
        [Description("Only used if no eye bones are found: camera height relative to the head bone.")]
        [DefaultValue(6f)]
        public float EyeOffsetFromHead { get; set; } = 6f;

        [Category("Camera")]
        [DisplayName("Eye height (fallback)")]
        [Description("Only used if no head bone is found: height above the character's origin (feet).")]
        [DefaultValue(150f)]
        public float EyeHeight { get; set; } = 150f;

        [Category("Camera")]
        [DisplayName("Look-down forward shift")]
        [Description("Looking down, the camera moves this much further forward (at the full look-down limit), so you see your chest from the front instead of down through your collar.")]
        [DefaultValue(8f)]
        public float LookDownForward { get; set; } = 8f;

        [Category("Camera")]
        [DisplayName("Keep face / neck mesh")]
        [Description("Only hair, glasses, mask, eyes and tongue are hidden; the face/neck mesh stays (seen from inside it is not drawn), so the neck is closed and the shadow keeps a head shape. Turn off if parts of the face show in front of the camera.")]
        [DefaultValue(true)]
        public bool KeepFaceMesh { get; set; } = true;

        [Category("Camera")]
        [DisplayName("Forward offset")]
        [Description("How far in front of the head centre the camera sits (in the view direction). 13 puts it just in front of the face, so running/sprinting does not dip into the head. Raise if you still see the inside of the head.")]
        [DefaultValue(18f)]
        public float CameraAhead { get; set; } = 18f;

        [Category("Camera")]
        [DisplayName("Extra ahead when moving")]
        [Description("While walking/running the camera moves further ahead of the head (full amount at sprint speed), so the head never clips into view in motion.")]
        [DefaultValue(28f)]
        public float MoveAheadMax { get; set; } = 28f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: extra ahead at speed")]
        [Description("The car camera moves this much further forward at full (dash) speed, so the car's stretching body never clips into view.")]
        [DefaultValue(60f)]
        public float CarMoveAhead { get; set; } = 60f;

        [Category("Camera")]
        [DisplayName("Character faces -Z")]
        [Description("Flip this if entering first person makes you face backwards instead of the way the character looks.")]
        [DefaultValue(false)]
        public bool CharacterFacesNegativeZ { get; set; } = false;

        [Category("Camera")]
        [DisplayName("Field of view")]
        [Description("Vertical field of view in degrees while in first person. 0 = keep the game's value.")]
        [DefaultValue(60f)]
        public float FieldOfView { get; set; } = 60f;

        [Category("Camera")]
        [DisplayName("Near clip plane")]
        [Description("Camera near clip distance while in first person. Lower values stop nearby characters/geometry from being cut open when very close. 0 = keep the game's value.")]
        [DefaultValue(3f)]
        public float NearClip { get; set; } = 3f;

        [Category("Camera")]
        [DisplayName("Transition time")]
        [Description("Seconds used to blend between third and first person.")]
        [DefaultValue(0.35f)]
        public float BlendTime { get; set; } = 0.35f;

        [Category("Camera")]
        [DisplayName("Head bob smoothing (seconds)")]
        [Description("Filters the animation sway of Joker's head (breathing, idle, walk cycle) out of the camera. Real movement is followed exactly. 0 = camera sits rigidly on the head bone, 0.3 = default, higher = steadier but reacts slower when Joker sits down / stands up.")]
        [DefaultValue(0.3f)]
        public float HeadBobSmoothing { get; set; } = 0.3f;

        [Category("Visibility")]
        [DisplayName("Keep people and objects solid up close")]
        [Description("In first person, models no longer fade / turn see-through when you get close (NPCs, props, food, Joker's own body). The game fades models near its own third-person camera, which in first person is not where you look from. Third person is unaffected.")]
        [DefaultValue(true)]
        public bool NoFadeUpClose { get; set; } = true;

        [Category("Visibility")]
        [DisplayName("... also in scenes and battle")]
        [Description("Apply the above during first-person dialogue scenes and battle too. Turn off if a scripted fade-in/out of a character looks wrong there.")]
        [DefaultValue(true)]
        public bool NoFadeInScenes { get; set; } = true;

        [Category("Visibility")]
        [DisplayName("Experimental: head via colour mask")]
        [Description("Experimental, OFF: hides the head by switching off its colour output instead of removing it. Tested in v0.20.12: the hair then shows as a flat-coloured shape in front of the camera and the shadow still has no head. Leave off.")]
        [DefaultValue(false)]
        public bool HeadColorMaskExperiment { get; set; } = false;

        // ---------------- Vehicle / Battle ----------------
        [Category("Mementos car / Battle")]
        [DisplayName("First person while driving (Mementos)")]
        [Description("R3/F6 also switches the Mementos car to a driver's-seat view. The view turns with the car; the right stick looks around. Steering is unchanged.")]
        [DefaultValue(true)]
        public bool FirstPersonInVehicle { get; set; } = true;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: camera forward")]
        [Description("Camera position along the car, from the front axle (game units, ~cm). + = forward. The windscreen is at about -10, the headlight eyes at about +70.")]
        [DefaultValue(45f)]
        public float CarCameraForward { get; set; } = 45f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: first-person steering")]
        [Description("Stick / WASD are taken relative to the car: W = straight on, A/D = steer, S = brake (the car cannot reverse - the game always drives it along its heading). Off = the game's own camera-relative controls.")]
        [DefaultValue(true)]
        public bool CarReverse { get; set; } = true;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: steering angle")]
        [Description("How far off its heading A/D steer the car (degrees). Lower = gentler turns.")]
        [DefaultValue(45f)]
        public float CarSteerAngle { get; set; } = 45f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: look left/right limit")]
        [Description("How far the view may turn away from the car's heading (degrees).")]
        [DefaultValue(40f)]
        public float CarYawLimit { get; set; } = 40f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: look up/down limit")]
        [Description("Up/down look limit in the car (degrees).")]
        [DefaultValue(20f)]
        public float CarPitchLimit { get; set; } = 20f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: camera height")]
        [Description("Camera height above the axles (game units). Headlight eyes are at about 70, the top of the windscreen at about 210.")]
        [DefaultValue(140f)]
        public float CarCamUp { get; set; } = 140f;

        [Category("Mementos car / Battle")]
        [DisplayName("Car: camera side")]
        [Description("Sideways offset (game units). Negative = left window, positive = right, 0 = centre. The car is about 150 wide.")]
        [DefaultValue(-40f)]
        public float CarCamSide { get; set; } = -40f;

        [Category("Mementos car / Battle")]
        [DisplayName("First person in battle")]
        [Description("During the battle's default camera (choosing commands, between actions) the view is from Joker's eyes, looking towards the enemies; the right stick looks around. Attack, skill and All-Out Attack cinematics keep the game's camera.")]
        [DefaultValue(true)]
        public bool FirstPersonInBattle { get; set; } = true;

        // ---------------- Scenes ----------------
        [Category("Scenes")]
        [DisplayName("Look around in scenes")]
        [Description("Stay in first person during dialogue, classroom scenes and other events in which Joker is present: the right stick looks around, Joker does not move. Scenes without Joker use the game camera. Press R3 during a scene to give that scene to the game camera.")]
        [DefaultValue(true)]
        public bool LookAroundInScenes { get; set; } = true;

        [Category("Scenes")]
        [DisplayName("Keep first person during room transitions")]
        [Description("Stay in first person (from Joker's eyes) while doors open and rooms load, instead of showing the game's transition camera.")]
        [DefaultValue(true)]
        public bool HoldFirstPersonInTransitions { get; set; } = true;

        [Category("Scenes")]
        [DisplayName("Player model prefix")]
        [Description("Mesh name prefix of the player model, used to find Joker in event scenes.")]
        [DefaultValue("c0001_")]
        public string PlayerModelPrefix { get; set; } = "c0001_";

        // ---------------- Visibility ----------------
        [Category("Visibility")]
        [DisplayName("Keep own body visible")]
        [Description("Stops the game from culling / fading out the controlled character while in first person, so you can look down at your body.")]
        [DefaultValue(true)]
        public bool KeepBodyVisible { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("First-person UI")]
        [Description("In first person, the UI elements listed below are not drawn (third person is unchanged).")]
        [DefaultValue(true)]
        public bool FirstPersonUi { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("Hide dialogue box")]
        [Description("Only used when Speech bubble is off: first person draws no dialogue text box at the bottom. Third person is unchanged.")]
        [DefaultValue(true)]
        public bool HideDialogueBox { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("Speech bubble")]
        [Description("First person only: while the speaking character is on screen, the dialogue window is drawn small beside their head and their portrait is hidden; when they are not in view, the normal text box and portrait return (cross-faded). Third person is unchanged.")]
        [DefaultValue(true)]
        public bool SpeechBubble { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("Speech bubble size")]
        [Description("Size of the speech bubble relative to the normal dialogue window (0.25 - 1).")]
        [DefaultValue(0.5f)]
        public float SpeechBubbleScale { get; set; } = 0.5f;

        [Category("First-person UI")]
        [DisplayName("Speech bubble height above head")]
        [Description("World units above the speaker's head bone the bubble is anchored to.")]
        [DefaultValue(12f)]
        public float SpeechBubbleHeadUp { get; set; } = 12f;

        [Category("First-person UI")]
        [DisplayName("Speech bubble gap")]
        [Description("Screen distance (1920x1080 units) between the head and the bubble.")]
        [DefaultValue(60f)]
        public float SpeechBubbleGap { get; set; } = 60f;

        [Category("First-person battle")]
        [DisplayName("Command labels")]
        [Description("First person, battle: the ORDER / PERSONA / GUN / ITEM / GUARD / ATTACK labels. Next to target = moved beside the target circle, Hidden = not drawn, Vanilla = where the game puts them (around Joker as seen by the battle camera).")]
        [DefaultValue(BattleLabelsMode.NextToTarget)]
        public BattleLabelsMode BattleCommandLabels { get; set; } = BattleLabelsMode.NextToTarget;

        [Category("First-person battle")]
        [DisplayName("Labels offset X")]
        [Description("Next to target: horizontal distance of the labels from the target circle (1920x1080 units, negative = left).")]
        [DefaultValue(-330f)]
        public float BattleLabelsOffsetX { get; set; } = -330f;

        [Category("First-person battle")]
        [DisplayName("Labels offset Y")]
        [Description("Next to target: vertical distance of the labels from the target circle (positive = down).")]
        [DefaultValue(0f)]
        public float BattleLabelsOffsetY { get; set; } = 0f;

        [Category("First-person battle")]
        [DisplayName("Labels size")]
        [Description("Next to target: size of the label group (1 = vanilla).")]
        [DefaultValue(0.8f)]
        public float BattleLabelsScale { get; set; } = 0.8f;

        [Category("First-person battle")]
        [DisplayName("Labels radius")]
        [Description("Labels and button icons within this distance (1920x1080 units) of Joker's spot in the game's battle view count as the command ring and are moved / hidden; everything else (bottom bar, enemy banner) stays vanilla.")]
        [DefaultValue(450f)]
        public float BattleLabelsRadius { get; set; } = 450f;

        [Category("First-person battle")]
        [DisplayName("Target height fallback")]
        [Description("Only when no enemy model is found where the target circle points: height above the floor at which the target is assumed (world units).")]
        [DefaultValue(60f)]
        public float BattleTargetHeight { get; set; } = 60f;

        [Category("First-person battle")]
        [DisplayName("Turn to selected target")]
        [Description("First person, battle: when the selected target changes (d-pad), the view turns to it like the vanilla camera. You can still look around afterwards.")]
        [DefaultValue(true)]
        public bool BattleSnapToTarget { get; set; } = true;

        [Category("First-person battle")]
        [DisplayName("Turn time")]
        [Description("Seconds for the turn to a newly selected target.")]
        [DefaultValue(0.3f)]
        public float BattleSnapTime { get; set; } = 0.3f;

        [Category("First-person battle")]
        [DisplayName("Target circle on the enemy")]
        [Description("First person, battle: the target circle (and the marks around it) are moved onto the selected enemy as seen in first person.")]
        [DefaultValue(true)]
        public bool BattleMoveTargetCircle { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("Battle UI probe (test)")]
        [Description("Test helper: in first person, F8 / F7 step through the remaining battle UI draw functions and hide one at a time (logged as '[battle probe] #n'). Used to find the red-black effect around the body.")]
        [DefaultValue(false)]
        public bool BattleUiProbe { get; set; } = false;

        [Category("First-person UI")]
        [DisplayName("Speech bubble side")]
        [Description("Which side of the speaker's head the bubble sits on. Auto = chosen once per speaker (right unless they are on the right of the screen) and kept; it only switches when the head nears the screen edge.")]
        [DefaultValue(BubbleSide.Auto)]
        public BubbleSide SpeechBubbleSide { get; set; } = BubbleSide.Auto;

        [Category("First-person UI")]
        [DisplayName("Guess speaker without match")]
        [Description("When the speaking character (from their portrait) cannot be found in the scene: on = put the bubble on the character nearest the view centre, off = show the normal text box instead.")]
        [DefaultValue(false)]
        public bool SpeechBubbleGuessSpeaker { get; set; } = false;

        [Category("First-person UI")]
        [DisplayName("Speech bubble lower by")]
        [Description("Moves the speech bubble down (1920x1080 units).")]
        [DefaultValue(50f)]
        public float SpeechBubbleOffsetY { get; set; } = 50f;

        [Category("First-person UI")]
        [DisplayName("Speech bubble fade time")]
        [Description("Seconds for the cross-fade between the bubble at the speaker and the normal text box + portrait when the speaker enters / leaves the view.")]
        [DefaultValue(0.25f)]
        public float SpeechBubbleFadeTime { get; set; } = 0.25f;

        [Category("First-person UI")]
        [DisplayName("Portraits in first person")]
        [Description("Portrait of the speaking character in first person. 'Only when speaker not in view' = hidden while you look at them (the bubble shows), shown with the normal text box when they are off screen. Joker's own portrait for answer choices always stays. Third person is unchanged.")]
        [DefaultValue(PortraitMode.OnlyWhenSpeakerNotInView)]
        public PortraitMode Portraits { get; set; } = PortraitMode.OnlyWhenSpeakerNotInView;

        [Category("First-person UI")]
        [DisplayName("Text box when speaker not in view")]
        [Description("Speech bubble on: when the speaking character is not on screen, show the normal text box at the bottom (on) or nothing (off).")]
        [DefaultValue(true)]
        public bool TextBoxWhenSpeakerNotInView { get; set; } = true;

        [Category("First-person UI")]
        [DisplayName("Speech bubble steadiness")]
        [Description("Seconds over which the bubble's anchor follows the speaker's head. Higher = steadier (head bob and idle motion filtered out), 0 = glued to the head bone. It still moves when you turn the camera, because it is attached to the person.")]
        [DefaultValue(0.6f)]
        public float SpeechBubbleSteadiness { get; set; } = 0.6f;

        [Category("First-person UI")]
        [DisplayName("Portrait probe (test)")]
        [Description("Test for finding the portrait: during the first dialogue in first person, the other UI draw callbacks are hidden one by one for 2.5 s each (logged). Runs once per game start.")]
        [DefaultValue(false)]
        public bool UiPortraitProbe { get; set; } = false;

        [Category("First-person UI")]
        [DisplayName("UI hidden in first person (extra)")]
        [Description("Comma-separated 2D draw callbacks (hex offsets in P5R.exe) that are not drawn while first person is on screen, e.g. the dialogue box and the speaker portrait. The debug log lists them as '[ui2d]'. Third person always draws everything.")]
        [DefaultValue("")]
        public string HiddenUi2D { get; set; } = "";

        [Category("Visibility")]
        [DisplayName("Hide own head")]
        [Description("Off (default): Joker's whole head is drawn (and in his shadow); the camera sits in front of the face. On: face, hair, glasses and eyes are hidden in first person (no head in the shadow).")]
        [DefaultValue(false)]
        public bool HideHead { get; set; } = false;

        [Category("Visibility")]
        [DisplayName("Hide own motion blur")]
        [Description("Hides the motion-blur copies built into Joker's model (Blur_body etc.) in first person. In third person they trail behind him; in first person they are drawn around the camera and look like a flickering second body / lingering silhouette.")]
        [DefaultValue(true)]
        public bool HideOwnMotionBlur { get; set; } = true;

        // ---------------- Debug ----------------
        [Category("Debug")]
        [DisplayName("Debug logging")]
        [Description("Write diagnostic information to the Reloaded-II console.")]
        [DefaultValue(false)]
        public bool DebugLog { get; set; } = false;

        [Category("Debug")]
        [DisplayName("Verbose diagnostics")]
        [Description("Development only: raw memory dumps on every R3 toggle, node dumps and per-frame movement traces in fpcam_log.txt. Leave off for normal play.")]
        [DefaultValue(false)]
        public bool VerboseDiagnostics { get; set; } = false;
    }

    /// <summary>
    /// Allows you to override certain aspects of the configuration creation process (e.g. create multiple configurations).
    /// Override elements in <see cref="ConfiguratorMixinBase"/> for finer control.
    /// </summary>
    public class ConfiguratorMixin : ConfiguratorMixinBase
    {
    }

    public enum BattleLabelsMode
    {
        NextToTarget,
        Hidden,
        Vanilla
    }

    public enum BubbleSide
    {
        Auto,
        Right,
        Left
    }

    public enum PortraitMode
    {
        OnlyWhenSpeakerNotInView,
        AlwaysHidden,
        AlwaysShown
    }
}
