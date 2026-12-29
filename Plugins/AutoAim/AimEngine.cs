// <copyright file="AimEngine.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace AutoAim
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteEnums.Entity;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;

    /// <summary>
    ///     Chooses which monster the cursor should be moved onto. It scores every hostile,
    ///     living monster in range (closer is better, higher rarity is better) and then takes
    ///     the best one that is on screen, in line of sight and not excluded by a buff.
    /// </summary>
    internal sealed class AimEngine
    {
        private readonly HashSet<string> skipBuffs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Candidate> candidates = new();
        private string skipBuffsSource = string.Empty;

        /// <summary>
        ///     The monster that was chosen.
        /// </summary>
        /// <param name="Entity">the monster entity.</param>
        /// <param name="Id">the entity id, used to keep the same target between searches.</param>
        internal readonly record struct Target(Entity Entity, uint Id);

        /// <summary>
        ///     Converts the monster position to a point in the game window (same coordinate
        ///     space as the overlay, so it can be drawn directly).
        /// </summary>
        /// <param name="entity">the monster.</param>
        /// <param name="verticalOffset">pixels added to Y (negative = up).</param>
        /// <param name="point">resulting point.</param>
        /// <returns>true when the position could be calculated.</returns>
        internal static bool TryGetScreenPoint(Entity entity, int verticalOffset, out Vector2 point)
        {
            point = default;
            if (!entity.TryGetComponent<Render>(out var render))
            {
                return false;
            }

            var world = Core.States.InGameStateObject.CurrentWorldInstance;
            point = world.WorldToScreen(render.WorldPosition, render.TerrainHeight);
            point.Y += verticalOffset;
            return true;
        }

        /// <summary>
        ///     Checks that a point lies inside the game window, away from the edges.
        /// </summary>
        /// <param name="point">point in game window coordinates.</param>
        /// <param name="margin">minimum distance from the window edge in pixels.</param>
        /// <returns>true when the point is usable.</returns>
        internal static bool IsOnScreen(Vector2 point, int margin)
        {
            var window = Core.Process.WindowArea;
            return point.X >= margin &&
                   point.Y >= margin &&
                   point.X <= window.Width - margin &&
                   point.Y <= window.Height - margin;
        }

        /// <summary>
        ///     Checks that a previously chosen monster is still alive.
        /// </summary>
        /// <param name="entity">the monster.</param>
        /// <returns>true when it can still be aimed at.</returns>
        internal static bool IsStillAlive(Entity entity) =>
            entity.TryGetComponent<Life>(out var life) && life.IsAlive;

        /// <summary>
        ///     Searches the best target.
        /// </summary>
        /// <param name="settings">plugin settings.</param>
        /// <param name="previousId">id of the target chosen last time (0 for none).</param>
        /// <returns>the best target or null when nothing qualifies.</returns>
        internal Target? FindBest(AutoAimSettings settings, uint previousId)
        {
            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            if (!area.Player.TryGetComponent<Render>(out var playerRender))
            {
                return null;
            }

            this.RefreshSkipBuffs(settings.SkipBuffs);
            var playerX = playerRender.GridPosition.X;
            var playerY = playerRender.GridPosition.Y;
            var range = Math.Max(1, settings.AimRange);

            this.candidates.Clear();
            foreach (var entity in area.AwakeEntities.Values)
            {
                if (entity.EntityType != EntityTypes.Monster ||
                    entity.EntityState == EntityStates.PinnacleBossHidden ||
                    entity.EntityState == EntityStates.MonsterFriendly)
                {
                    continue;
                }

                if (!entity.TryGetComponent<Life>(out var life) || !life.IsAlive)
                {
                    continue;
                }

                if (entity.TryGetComponent<Targetable>(out var targetable) && !targetable.IsTargetable)
                {
                    continue;
                }

                if (!entity.TryGetComponent<Render>(out var render))
                {
                    continue;
                }

                var dx = render.GridPosition.X - playerX;
                var dy = render.GridPosition.Y - playerY;
                var distance = MathF.Sqrt((dx * dx) + (dy * dy));
                if (distance > range)
                {
                    continue;
                }

                var closeness = 1f - (distance / range);
                var score = closeness * closeness * 100f;
                score += this.RarityBonus(entity, settings);
                if (settings.LowLifeBonus > 0)
                {
                    score += settings.LowLifeBonus * (1f - (life.Health.CurrentInPercent() / 100f));
                }

                if (entity.Id == previousId)
                {
                    score += settings.StickyBonus;
                }

                this.candidates.Add(new Candidate(entity, score, render.GridPosition.X, render.GridPosition.Y));
            }

            this.candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            foreach (var candidate in this.candidates)
            {
                if (!TryGetScreenPoint(candidate.Entity, settings.VerticalOffsetPx, out var point) ||
                    !IsOnScreen(point, settings.ScreenMarginPx))
                {
                    continue;
                }

                if (settings.RequireLineOfSight &&
                    !HasLineOfSight(area, playerX, playerY, candidate.X, candidate.Y, settings.LineOfSightTolerance))
                {
                    continue;
                }

                if (this.HasSkipBuff(candidate.Entity))
                {
                    continue;
                }

                if (settings.SkipInvulnerable && IsInvulnerable(candidate.Entity))
                {
                    continue;
                }

                return new Target(candidate.Entity, candidate.Entity.Id);
            }

            return null;
        }

        private static bool HasLineOfSight(AreaInstance area, float fromX, float fromY, float toX, float toY, int tolerance)
        {
            var walkable = area.GridWalkableData;
            var bytesPerRow = area.TerrainMetadata.BytesPerRow;
            if (walkable == null || walkable.Length == 0 || bytesPerRow <= 0)
            {
                // No terrain data available, do not block anything.
                return true;
            }

            var x = (int)fromX;
            var y = (int)fromY;
            var endX = (int)toX;
            var endY = (int)toY;
            var startX = x;
            var startY = y;

            var dx = Math.Abs(endX - x);
            var dy = -Math.Abs(endY - y);
            var stepX = x < endX ? 1 : -1;
            var stepY = y < endY ? 1 : -1;
            var error = dx + dy;
            var blocked = 0;

            // The step cap only protects against absurd coordinates.
            for (var i = 0; i < 1024; i++)
            {
                var isEndPoint = (x == startX && y == startY) || (x == endX && y == endY);
                if (!isEndPoint && !IsWalkable(walkable, bytesPerRow, x, y))
                {
                    blocked++;
                    if (blocked > tolerance)
                    {
                        return false;
                    }
                }

                if (x == endX && y == endY)
                {
                    break;
                }

                var doubled = 2 * error;
                if (doubled >= dy)
                {
                    error += dy;
                    x += stepX;
                }

                if (doubled <= dx)
                {
                    error += dx;
                    y += stepY;
                }
            }

            return true;
        }

        private static bool IsWalkable(byte[] walkable, int bytesPerRow, int x, int y)
        {
            if (x < 0 || y < 0)
            {
                return false;
            }

            var index = (y * bytesPerRow) + (x / 2);
            if ((uint)index >= (uint)walkable.Length)
            {
                return false;
            }

            var shift = (x & 1) == 0 ? 0 : 4;
            return ((walkable[index] >> shift) & 0xF) != 0;
        }

        private static bool IsInvulnerable(Entity entity)
        {
            if (!entity.TryGetComponent<Stats>(out var stats))
            {
                return false;
            }

            return HasCannotBeDamaged(stats.StatsChangedByBuffAndActions) ||
                   HasCannotBeDamaged(stats.StatsChangedByItems);
        }

        private static bool HasCannotBeDamaged(Dictionary<GameStats, int> stats)
        {
            if (stats == null)
            {
                return false;
            }

            return (stats.TryGetValue(GameStats.cannot_be_damaged, out var first) && first != 0) ||
                   (stats.TryGetValue(GameStats.base_cannot_be_damaged, out var second) && second != 0);
        }

        private float RarityBonus(Entity entity, AutoAimSettings settings)
        {
            if (!entity.TryGetComponent<ObjectMagicProperties>(out var magic))
            {
                return 0f;
            }

            return magic.Rarity switch
            {
                Rarity.Magic => settings.MagicBonus,
                Rarity.Rare => settings.RareBonus,
                Rarity.Unique => settings.UniqueBonus,
                _ => 0f,
            };
        }

        private bool HasSkipBuff(Entity entity)
        {
            if (this.skipBuffs.Count == 0 || !entity.TryGetComponent<Buffs>(out var buffs))
            {
                return false;
            }

            foreach (var name in buffs.StatusEffects.Keys)
            {
                if (this.skipBuffs.Contains(name))
                {
                    return true;
                }
            }

            return false;
        }

        private void RefreshSkipBuffs(string? source)
        {
            source ??= string.Empty;
            if (string.Equals(source, this.skipBuffsSource, StringComparison.Ordinal))
            {
                return;
            }

            this.skipBuffsSource = source;
            this.skipBuffs.Clear();
            var parts = source.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                var name = part.Replace(" ", string.Empty);
                if (name.Length > 0)
                {
                    this.skipBuffs.Add(name);
                }
            }
        }

        private readonly record struct Candidate(Entity Entity, float Score, float X, float Y);
    }
}
