// <copyright file="AutoAimSettings.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace AutoAim
{
    using ClickableTransparentOverlay.Win32;
    using GameHelper.Plugin;

    /// <summary>
    ///     How the aiming is switched on.
    /// </summary>
    public enum AimActivation
    {
        /// <summary>
        ///     Aim only while the hold key is pressed.
        /// </summary>
        HoldKey = 0,

        /// <summary>
        ///     Press the toggle key once to start aiming and again to stop.
        /// </summary>
        ToggleKey = 1,
    }

    /// <summary>
    ///     <see cref="AutoAimCore" /> plugin settings. Public fields are serialized
    ///     (see <see cref="AutoAimCore" /> for the serializer options).
    /// </summary>
    public sealed class AutoAimSettings : IPSettings
    {
        /// <summary>Master switch of the plugin.</summary>
        public bool Enabled = true;

        /// <summary>How aiming is activated.</summary>
        public AimActivation Activation = AimActivation.HoldKey;

        /// <summary>Key that has to be held when <see cref="Activation"/> is hold.</summary>
        public VK HoldKey = VK.XBUTTON1;

        /// <summary>Key that toggles aiming when <see cref="Activation"/> is toggle.</summary>
        public VK ToggleKey = VK.F6;

        /// <summary>Maximum distance (grid units) of a monster that can be aimed at.</summary>
        public int AimRange = 60;

        /// <summary>Only aim at monsters that are in line of sight.</summary>
        public bool RequireLineOfSight = true;

        /// <summary>How many blocked terrain cells on the line are still tolerated.</summary>
        public int LineOfSightTolerance = 1;

        /// <summary>Skip monsters that are currently invulnerable (cannot be damaged).</summary>
        public bool SkipInvulnerable = true;

        /// <summary>Comma separated list of monster buff names. Monsters with one of them are skipped.</summary>
        public string SkipBuffs = "hidden_monster,frozen_in_time";

        /// <summary>Target score bonus for magic monsters.</summary>
        public int MagicBonus = 5;

        /// <summary>Target score bonus for rare monsters.</summary>
        public int RareBonus = 20;

        /// <summary>Target score bonus for unique monsters.</summary>
        public int UniqueBonus = 40;

        /// <summary>Target score bonus for monsters with little life left (0 = off).</summary>
        public int LowLifeBonus = 0;

        /// <summary>Score bonus for keeping the current target, so the cursor does not flicker between monsters.</summary>
        public int StickyBonus = 12;

        /// <summary>Milliseconds between two target searches.</summary>
        public int UpdateIntervalMs = 25;

        /// <summary>Vertical offset (pixels) added to the aim point. Negative moves the aim point up.</summary>
        public int VerticalOffsetPx = -15;

        /// <summary>Monsters closer than this many pixels to the window edge are ignored.</summary>
        public int ScreenMarginPx = 40;

        /// <summary>Cursor smoothing, 0 = jump straight onto the target, 90 = very slow.</summary>
        public int SmoothingPercent = 0;

        /// <summary>Allow the plugin to work in hideouts (it never works in towns).</summary>
        public bool RunInHideout = false;

        /// <summary>Only calculate and draw the target, never move the cursor. Good for testing.</summary>
        public bool DryRun = false;

        /// <summary>Draw a ring around the chosen target.</summary>
        public bool ShowTargetMarker = true;

        /// <summary>Show a small status line (active / paused and why).</summary>
        public bool ShowStatus = true;
    }
}
