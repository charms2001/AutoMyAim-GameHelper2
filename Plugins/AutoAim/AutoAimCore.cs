// <copyright file="AutoAimCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace AutoAim
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Numerics;
    using System.Text.Json;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.Utils;
    using ImGuiNET;
    using Win32Utils = ClickableTransparentOverlay.Win32.Utils;

    /// <summary>
    ///     Moves the mouse cursor onto the best hostile monster near the player while the
    ///     aim key is held (or after the toggle key was pressed). The player still uses
    ///     skills by pressing their own keys, this plugin only aims.
    /// </summary>
    public sealed class AutoAimCore : PCore<AutoAimSettings>
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            IncludeFields = true,
            WriteIndented = true,
        };

        private readonly AimEngine engine = new();
        private AimEngine.Target? target;
        private uint previousTargetId;
        private bool toggledOn;
        private long lastSearchTimestamp;
        private string status = string.Empty;
        private bool statusIsWarning;

        private string SettingsPath => Path.Join(this.DllDirectory, "config", "settings.json");

        /// <inheritdoc/>
        public override void OnEnable(bool isGameOpened)
        {
            this.LoadSettings();
            this.ResetTarget();
            this.toggledOn = false;
        }

        /// <inheritdoc/>
        public override void OnDisable()
        {
            this.ResetTarget();
            this.toggledOn = false;
        }

        /// <inheritdoc/>
        public override void SaveSettings()
        {
            this.Sanitize();
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
            var temporaryPath = this.SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this.Settings, JsonOptions));
            File.Move(temporaryPath, this.SettingsPath, overwrite: true);
        }

        /// <inheritdoc/>
        public override void DrawSettings()
        {
            var settings = this.Settings;
            ImGui.Checkbox(this.PluginText.Label("settings.enabled", "Enable auto aim", "AimEnabled"), ref settings.Enabled);
            ImGui.Separator();

            ImGui.Text(this.PluginText.T("settings.activation", "Activation:"));
            ImGui.SameLine();
            if (ImGui.RadioButton(this.PluginText.Label("settings.activation.hold", "Hold a key", "AimActHold"), settings.Activation == AimActivation.HoldKey))
            {
                settings.Activation = AimActivation.HoldKey;
            }

            ImGui.SameLine();
            if (ImGui.RadioButton(this.PluginText.Label("settings.activation.toggle", "Toggle with a key", "AimActToggle"), settings.Activation == AimActivation.ToggleKey))
            {
                settings.Activation = AimActivation.ToggleKey;
            }

            var holdKey = settings.HoldKey;
            if (ImGuiHelper.NonContinuousEnumComboBox(this.PluginText.Label("settings.hold_key", "Hold key", "AimHoldKey"), ref holdKey))
            {
                settings.HoldKey = holdKey;
            }

            var toggleKey = settings.ToggleKey;
            if (ImGuiHelper.NonContinuousEnumComboBox(this.PluginText.Label("settings.toggle_key", "Toggle key", "AimToggleKey"), ref toggleKey))
            {
                settings.ToggleKey = toggleKey;
            }

            ImGui.Separator();
            ImGui.SliderInt(this.PluginText.Label("settings.range", "Aim range", "AimRange"), ref settings.AimRange, 10, 150);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.range.tooltip", "Distance in grid units, the same units as the inner/outer circle of the AutoHotKeyTrigger plugin. Monsters further away are ignored."));
            ImGui.Checkbox(this.PluginText.Label("settings.los", "Require line of sight", "AimLos"), ref settings.RequireLineOfSight);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.los.tooltip", "Skip monsters behind walls. Uses the walkable terrain between you and the monster."));
            if (settings.RequireLineOfSight)
            {
                ImGui.SliderInt(this.PluginText.Label("settings.los_tolerance", "Blocked cells allowed", "AimLosTolerance"), ref settings.LineOfSightTolerance, 0, 10);
            }

            ImGui.Checkbox(this.PluginText.Label("settings.skip_invulnerable", "Skip invulnerable monsters", "AimSkipInvuln"), ref settings.SkipInvulnerable);
            ImGui.InputText(this.PluginText.Label("settings.skip_buffs", "Skip monsters with these buffs", "AimSkipBuffs"), ref settings.SkipBuffs, 500);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.skip_buffs.tooltip", "Comma separated buff names, for example: hidden_monster,frozen_in_time. Use the AutoHotKeyTrigger mouse-over buff window to find buff names."));

            ImGui.Separator();
            ImGui.Text(this.PluginText.T("settings.priority", "Target priority (higher = preferred)"));
            ImGui.SliderInt(this.PluginText.Label("settings.bonus_magic", "Magic monster bonus", "AimBonusMagic"), ref settings.MagicBonus, 0, 100);
            ImGui.SliderInt(this.PluginText.Label("settings.bonus_rare", "Rare monster bonus", "AimBonusRare"), ref settings.RareBonus, 0, 100);
            ImGui.SliderInt(this.PluginText.Label("settings.bonus_unique", "Unique monster bonus", "AimBonusUnique"), ref settings.UniqueBonus, 0, 100);
            ImGui.SliderInt(this.PluginText.Label("settings.bonus_low_life", "Low life bonus", "AimBonusLowLife"), ref settings.LowLifeBonus, 0, 100);
            ImGui.SliderInt(this.PluginText.Label("settings.bonus_sticky", "Keep current target bonus", "AimBonusSticky"), ref settings.StickyBonus, 0, 100);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.bonus_sticky.tooltip", "Higher values make the cursor stay on the current monster instead of jumping between monsters of similar score."));

            ImGui.Separator();
            ImGui.SliderInt(this.PluginText.Label("settings.interval", "Target search interval (ms)", "AimInterval"), ref settings.UpdateIntervalMs, 10, 200);
            ImGui.SliderInt(this.PluginText.Label("settings.vertical_offset", "Vertical aim offset (px)", "AimVerticalOffset"), ref settings.VerticalOffsetPx, -150, 150);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.vertical_offset.tooltip", "Added to the monster position on screen. Negative values aim higher, towards the body of the monster."));
            ImGui.SliderInt(this.PluginText.Label("settings.margin", "Screen edge margin (px)", "AimMargin"), ref settings.ScreenMarginPx, 0, 300);
            ImGui.SliderInt(this.PluginText.Label("settings.smoothing", "Cursor smoothing (%)", "AimSmoothing"), ref settings.SmoothingPercent, 0, 95);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.smoothing.tooltip", "0 jumps straight onto the target. Higher values move the cursor part of the way each frame."));

            ImGui.Separator();
            ImGui.Checkbox(this.PluginText.Label("settings.hideout", "Work in hideout", "AimHideout"), ref settings.RunInHideout);
            ImGui.Checkbox(this.PluginText.Label("settings.dry_run", "Test mode (do not move the cursor)", "AimDryRun"), ref settings.DryRun);
            ImGuiHelper.ToolTip(this.PluginText.T("settings.dry_run.tooltip", "Only shows which monster would be aimed at. Use this to check the settings first."));
            ImGui.Checkbox(this.PluginText.Label("settings.marker", "Draw a ring around the target", "AimMarker"), ref settings.ShowTargetMarker);
            ImGui.Checkbox(this.PluginText.Label("settings.status", "Show status text", "AimStatus"), ref settings.ShowStatus);

            ImGui.Separator();
            if (ImGui.Button(this.PluginText.Label("settings.reset", "Reset to defaults", "AimReset")))
            {
                this.Settings = new AutoAimSettings();
            }
        }

        /// <inheritdoc/>
        public override void DrawUI()
        {
            var settings = this.Settings;
            if (!settings.Enabled)
            {
                this.ResetTarget();
                return;
            }

            if (!this.CanRun(out var reason))
            {
                this.ResetTarget();

                // Only explain why nothing happens when the user is actually trying to aim.
                this.SetStatus(this.WantsToAim() ? reason : string.Empty, true);
                this.DrawStatus();
                return;
            }

            if (!this.IsActivated())
            {
                this.ResetTarget();
                this.SetStatus(string.Empty, false);
                return;
            }

            this.UpdateTarget();
            if (this.target is { } current &&
                AimEngine.TryGetScreenPoint(current.Entity, settings.VerticalOffsetPx, out var point) &&
                AimEngine.IsOnScreen(point, settings.ScreenMarginPx))
            {
                this.SetStatus(
                    settings.DryRun
                        ? this.PluginText.T("status.dry_run", "Auto aim is active (test mode, cursor is not moved).")
                        : this.PluginText.T("status.active", "Auto aim is active."),
                    false);
                if (settings.ShowTargetMarker)
                {
                    ImGui.GetBackgroundDrawList().AddCircle(point, 18f, ImGuiHelper.Color(255, 60, 60, 230), 24, 2f);
                }

                if (!settings.DryRun)
                {
                    this.MoveCursorTowards(point);
                }
            }
            else
            {
                this.SetStatus(this.PluginText.T("status.no_target", "Auto aim is active, no valid target."), false);
            }

            this.DrawStatus();
        }

        private void LoadSettings()
        {
            var path = this.SettingsPath;
            if (File.Exists(path))
            {
                try
                {
                    var loaded = JsonSerializer.Deserialize<AutoAimSettings>(File.ReadAllText(path), JsonOptions);
                    if (loaded != null)
                    {
                        this.Settings = loaded;
                    }
                }
                catch (Exception ex)
                {
                    // Never overwrite a file we could not read, keep it for the user and start with defaults.
                    Console.WriteLine($"[AutoAim] Could not read settings, using defaults: {ex.Message}");
                    try
                    {
                        File.Move(path, path + ".corrupt", overwrite: true);
                    }
                    catch (Exception moveEx)
                    {
                        Console.WriteLine($"[AutoAim] Could not keep the unreadable settings file: {moveEx.Message}");
                    }

                    this.Settings = new AutoAimSettings();
                }
            }

            this.Sanitize();
        }

        private void Sanitize()
        {
            var settings = this.Settings;
            settings.AimRange = Math.Clamp(settings.AimRange, 10, 150);
            settings.LineOfSightTolerance = Math.Clamp(settings.LineOfSightTolerance, 0, 10);
            settings.MagicBonus = Math.Clamp(settings.MagicBonus, 0, 100);
            settings.RareBonus = Math.Clamp(settings.RareBonus, 0, 100);
            settings.UniqueBonus = Math.Clamp(settings.UniqueBonus, 0, 100);
            settings.LowLifeBonus = Math.Clamp(settings.LowLifeBonus, 0, 100);
            settings.StickyBonus = Math.Clamp(settings.StickyBonus, 0, 100);
            settings.UpdateIntervalMs = Math.Clamp(settings.UpdateIntervalMs, 10, 200);
            settings.VerticalOffsetPx = Math.Clamp(settings.VerticalOffsetPx, -150, 150);
            settings.ScreenMarginPx = Math.Clamp(settings.ScreenMarginPx, 0, 300);
            settings.SmoothingPercent = Math.Clamp(settings.SmoothingPercent, 0, 95);
            settings.SkipBuffs ??= string.Empty;
        }

        private bool CanRun(out string reason)
        {
            var gameState = Core.States.GameCurrentState;
            if (gameState != GameStateTypes.InGameState)
            {
                reason = gameState == GameStateTypes.EscapeState
                    ? this.PluginText.T("status.pause_menu", "Paused: the pause menu is open.")
                    : this.PluginText.F("status.not_in_game", "Paused: the game state is {0}.", gameState);
                return false;
            }

            if (!Core.Process.Foreground)
            {
                reason = this.PluginText.T("status.not_foreground", "Paused: the game window is not in front.");
                return false;
            }

            if (Core.GHSettings.EnableControllerMode)
            {
                reason = this.PluginText.T("status.controller", "Paused: controller mode is enabled.");
                return false;
            }

            var inGame = Core.States.InGameStateObject;
            var areaDetails = inGame.CurrentWorldInstance.AreaDetails;
            if (areaDetails.IsTown)
            {
                reason = this.PluginText.T("status.town", "Paused: you are in town.");
                return false;
            }

            if (!this.Settings.RunInHideout && areaDetails.IsHideout)
            {
                reason = this.PluginText.T("status.hideout", "Paused: you are in the hideout.");
                return false;
            }

            if (!inGame.CurrentAreaInstance.Player.TryGetComponent<Life>(out var life) ||
                !life.IsAlive ||
                life.Health.Current <= 0)
            {
                reason = this.PluginText.T("status.dead", "Paused: the player is dead.");
                return false;
            }

            var ui = inGame.GameUi;
            if (ui.IsPauseMenuOpen || ui.IsAnyLargePanelOpen)
            {
                reason = this.PluginText.T("status.panel", "Paused: a game panel is open.");
                return false;
            }

            if (ui.ChatParent.IsChatActive)
            {
                reason = this.PluginText.T("status.chat", "Paused: the chat box is active.");
                return false;
            }

            if (ImGui.GetIO().WantCaptureMouse)
            {
                reason = this.PluginText.T("status.overlay", "Paused: the mouse is over an overlay window.");
                return false;
            }

            reason = string.Empty;
            return true;
        }

        private bool WantsToAim() =>
            this.Settings.Activation == AimActivation.HoldKey
                ? Win32Utils.IsKeyPressed(this.Settings.HoldKey)
                : this.toggledOn;

        private bool IsActivated()
        {
            var settings = this.Settings;
            if (settings.Activation == AimActivation.HoldKey)
            {
                return Win32Utils.IsKeyPressed(settings.HoldKey);
            }

            if (Win32Utils.IsKeyPressedAndNotTimeout(settings.ToggleKey, 250))
            {
                this.toggledOn = !this.toggledOn;
            }

            return this.toggledOn;
        }

        private void UpdateTarget()
        {
            if (this.target is { } existing && !AimEngine.IsStillAlive(existing.Entity))
            {
                this.target = null;
            }

            var now = Stopwatch.GetTimestamp();
            var elapsedMs = (now - this.lastSearchTimestamp) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < this.Settings.UpdateIntervalMs)
            {
                return;
            }

            this.lastSearchTimestamp = now;
            this.target = this.engine.FindBest(this.Settings, this.previousTargetId);
            this.previousTargetId = this.target?.Id ?? 0;
        }

        private void MoveCursorTowards(Vector2 point)
        {
            var window = Core.Process.WindowArea;
            var targetX = window.X + point.X;
            var targetY = window.Y + point.Y;
            if (!Native.TryGetCursor(out var cursorX, out var cursorY))
            {
                return;
            }

            var follow = 1f - (this.Settings.SmoothingPercent / 100f);
            var nextX = (int)MathF.Round(cursorX + ((targetX - cursorX) * follow));
            var nextY = (int)MathF.Round(cursorY + ((targetY - cursorY) * follow));
            if (Math.Abs(nextX - cursorX) <= 2 && Math.Abs(nextY - cursorY) <= 2)
            {
                return;
            }

            Native.MoveCursor(nextX, nextY);
        }

        private void ResetTarget()
        {
            this.target = null;
            this.previousTargetId = 0;
        }

        private void SetStatus(string text, bool isWarning)
        {
            this.status = text;
            this.statusIsWarning = isWarning;
        }

        private void DrawStatus()
        {
            if (!this.Settings.ShowStatus || string.IsNullOrEmpty(this.status))
            {
                return;
            }

            var color = this.statusIsWarning ? ImGuiHelper.Color(255, 160, 0, 255) : ImGuiHelper.Color(120, 255, 120, 255);
            ImGui.GetBackgroundDrawList().AddText(new Vector2(20f, 120f), color, this.status);
        }
    }
}
