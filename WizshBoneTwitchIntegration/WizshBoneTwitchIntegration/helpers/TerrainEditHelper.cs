using Jotunn.Managers;
using System.Collections.Generic;
using WizshBoneTwitchIntegration.TwitchApi.Models;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Exceptions;
using WizshBoneTwitchIntegration.Models;
using WizshBoneTwitchIntegration.Types;

namespace WizshBoneTwitchIntegration.Helpers
{
    internal static class TerrainEditHelper
    {
        private const float ResetRadiusBuffer = 3f;

        public static void ApplyTerrainEdit(TerrainEditData data, CustomRewardEvent customRewardEvent, bool ignoreWard)
        {
            Vector3 playerPos = Player.m_localPlayer.transform.position;
            if (ZoneSystem.instance != null)
                ZoneSystem.instance.GetGroundHeight(playerPos, out playerPos.y);

            // Apply position offset relative to player facing direction
            Vector3 forward = Player.m_localPlayer.transform.forward;
            Vector3 right   = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 offset  = data.positionOffset.ToVector();
            Vector3 origin  = playerPos
                            + forward * offset.z
                            + right   * offset.x
                            + Vector3.up * offset.y;

            TerrainOp.Settings settings = BuildSettings(data);
            float resetRadius = GetResetRadius(data, settings);

            // Also when the streamer stands outside the zone but the edit reaches into it. Thrown, so it is refunded.
            // The radius of the reset, not of the edit: the reset reaches further, and puts the ground a player changed
            // inside the zone back to the world seed too.
            if (!ignoreWard && OverlapsWithSafeZone(origin, resetRadius))
            {
                customRewardEvent.RejectReason = "the terrain edit is too close to a safe zone!";
                throw new RedeemException("Terrain edit overlaps with a safe zone", ExceptionType.Warning);
            }

            if (data.announceMessage != null)
                Player.m_localPlayer.Message(
                    MessageHud.MessageType.Center,
                    MessageHelper.ParseVariables("{{user}}", customRewardEvent.RedeemerName, data.announceMessage),
                    3000
                );

            if (data.noFallDamage)
                Player.m_localPlayer.GetSEMan().AddStatusEffect(WizshBoneTwitchIntegration.Instance.effects.NoFallDamage);

            List<Vector3> stamps = GetStamps(data, origin, forward);

            if (!HasHeightmap(origin, settings.GetRadius()))
                Jotunn.Logger.LogWarning("TerrainEditHelper: No Heightmap found at position.");

            // A fall (or a dip into water) shortly after this edit is credited to the redeemer.
            DeathCreditHelper.NoteTerrainEdit(customRewardEvent, data.noFallDamage);

            // Always spawned, also for permanent edits (duration <= 0). The marker carries the edit itself: only the
            // owner of a piece of terrain can save it (TerrainComp.Save), so each owner applies its own part from the
            // marker (TwitchTerrainReset.Poll). This game applies its own parts right away, in Initialize. It is also
            // what WBTIRemoveTerrainEdit finds to undo the edit. Through ZNetViewHelper (marks it as a redeem spawn)
            // and tagged with the redeemer, so a reset - which can drop the streamer off raised ground - credits the
            // same viewer.
            GameObject marker = ZNetViewHelper.Instantiate(WizshBoneTwitchIntegration.Instance.prefabs.TerrainEdit, origin, Quaternion.identity);
            RedeemerTagHelper.Apply(marker, customRewardEvent);
            marker.GetComponent<TwitchTerrainReset>().Initialize(origin, resetRadius, data.duration, SerializeEdit(settings, stamps));

            SpawnEffects(origin);
        }

        // Bounding circle around origin that covers the whole edit. Rectangle/Chevron stamp the brush
        // along a wall reaching about raiseRadius from origin, so the brush radius alone would miss most of it.
        private static float GetResetRadius(TerrainEditData data, TerrainOp.Settings settings)
        {
            float radius = settings.GetRadius() + ResetRadiusBuffer;

            if (data.shape == "Rectangle" || data.shape == "Chevron")
                radius += data.raiseRadius;

            return radius;
        }

        private static bool OverlapsWithSafeZone(Vector3 origin, float radius)
        {
            return TwitchSafeZone.OverlapsSafeZone(origin, radius);
        }

        private static bool HasHeightmap(Vector3 pos, float radius)
        {
            List<Heightmap> heightmaps = new List<Heightmap>();
            Heightmap.FindHeightmap(pos, radius, heightmaps);
            return heightmaps.Count > 0;
        }

        // The brush positions of an edit, in the order they are applied.
        private static List<Vector3> GetStamps(TerrainEditData data, Vector3 origin, Vector3 forward)
        {
            List<Vector3> stamps = new List<Vector3>();

            switch (data.shape)
            {
                case "Rectangle":
                    AddRectangleWall(stamps, origin, forward, width: data.raiseRadius * 2f, stepSize: 1f);
                    break;
                case "Chevron":
                    AddChevronWall(stamps, origin, forward, armLength: data.raiseRadius, armAngleDegrees: 45f, stepSize: 1f);
                    break;
                default: // Circle
                    stamps.Add(origin);
                    break;
            }

            return stamps;
        }

        private static void AddRectangleWall(List<Vector3> stamps, Vector3 origin, Vector3 forward, float width, float stepSize)
        {
            // origin is the center - spread symmetrically left and right
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            int steps = Mathf.RoundToInt(width / stepSize);

            for (int i = -steps / 2; i <= steps / 2; i++)
                stamps.Add(origin + right * (i * stepSize));
        }

        private static void AddChevronWall(List<Vector3> stamps, Vector3 origin, Vector3 forward, float armLength, float armAngleDegrees, float stepSize)
        {
            Vector3 right    = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 leftDir  = (forward + Quaternion.Euler(0, -armAngleDegrees, 0) * right).normalized;
            Vector3 rightDir = (forward + Quaternion.Euler(0,  armAngleDegrees, 0) * right).normalized;

            // Shift tip back by half the arm length so the midpoint of both arms
            // sits at origin - making origin the geometric center of the chevron
            Vector3 tip   = origin - forward * (armLength / 2f);
            int     steps = Mathf.RoundToInt(armLength / stepSize);

            for (int i = 0; i <= steps; i++)
            {
                float t = i * stepSize;
                stamps.Add(tip + leftDir  * t);
                stamps.Add(tip + rightDir * t);
            }
        }

        // ── the edit as stored on its marker ─────────────────────────────────

        private const int EditDataVersion = 1;

        // The settings BuildSettings fills in, and the stamps. Every other setting keeps the default of a new
        // TerrainOp.Settings, the same on every game. Not vanilla's TerrainOp.Settings.Serialize: that only sends a
        // prefab name, looked up in ObjectDB on the other side.
        private static byte[] SerializeEdit(TerrainOp.Settings settings, List<Vector3> stamps)
        {
            ZPackage pkg = new ZPackage();
            pkg.Write(EditDataVersion);

            pkg.Write(settings.m_level);
            pkg.Write(settings.m_levelOffset);
            pkg.Write(settings.m_levelRadius);
            pkg.Write(settings.m_square);

            pkg.Write(settings.m_raise);
            pkg.Write(settings.m_raiseDelta);
            pkg.Write(settings.m_raisePower);
            pkg.Write(settings.m_raiseRadius);

            pkg.Write(settings.m_smooth);
            pkg.Write(settings.m_smoothRadius);
            pkg.Write(settings.m_smoothPower);

            pkg.Write(settings.m_paintCleared);
            pkg.Write(settings.m_paintHeightCheck);
            pkg.Write(settings.m_paintRadius);
            pkg.Write((int)settings.m_paintType);

            pkg.Write(stamps.Count);

            foreach (Vector3 stamp in stamps)
                pkg.Write(stamp);

            return pkg.GetArray();
        }

        public static bool TryDeserializeEdit(byte[] data, out TerrainOp.Settings settings, out List<Vector3> stamps)
        {
            settings = null;
            stamps = null;

            if (data == null || data.Length == 0)
                return false;

            try
            {
                ZPackage pkg = new ZPackage(data);

                if (pkg.ReadInt() != EditDataVersion)
                    return false;

                settings = new TerrainOp.Settings
                {
                    m_level            = pkg.ReadBool(),
                    m_levelOffset      = pkg.ReadSingle(),
                    m_levelRadius      = pkg.ReadSingle(),
                    m_square           = pkg.ReadBool(),

                    m_raise            = pkg.ReadBool(),
                    m_raiseDelta       = pkg.ReadSingle(),
                    m_raisePower       = pkg.ReadSingle(),
                    m_raiseRadius      = pkg.ReadSingle(),

                    m_smooth           = pkg.ReadBool(),
                    m_smoothRadius     = pkg.ReadSingle(),
                    m_smoothPower      = pkg.ReadSingle(),

                    m_paintCleared     = pkg.ReadBool(),
                    m_paintHeightCheck = pkg.ReadBool(),
                    m_paintRadius      = pkg.ReadSingle(),
                    m_paintType        = (TerrainModifier.PaintType)pkg.ReadInt(),
                };

                int count = pkg.ReadInt();
                stamps = new List<Vector3>(count);

                for (int i = 0; i < count; i++)
                    stamps.Add(pkg.ReadVector3());

                return true;
            }
            catch (System.Exception e)
            {
                Jotunn.Logger.LogError("TerrainEditHelper.TryDeserializeEdit failed: " + e);
                settings = null;
                stamps = null;
                return false;
            }
        }

        // ── applying and undoing, each owner its own part ────────────────────

        // Per piece of terrain (its TerrainComp's ZDO): the markers whose edit it holds, written by its owner in the
        // same step as the terrain data, so an edit can't be applied twice or be missed. Kept until the reset.
        private static readonly int s_appliedEditsHash = "WBTI_TerrainEdits_Applied".GetStableHashCode();

        // The markers this piece was reset for, so the marker's owner knows when every part is done. Only needed
        // until the marker is removed right after, so the last few are enough.
        private static readonly int s_resetEditsHash = "WBTI_TerrainEdits_Reset".GetStableHashCode();
        private const int MaxResetEntries = 32;

        /// <summary>
        /// Applies the edit to every piece of terrain this game owns that doesn't hold it yet. Only with
        /// <paramref name="mayCreate"/> (the spawning game, at the redeem) is a TerrainComp created where there is
        /// none, as before; that game then owns it and applies right away.
        /// </summary>
        public static void ApplyOwnedParts(ZDOID markerId, TerrainOp.Settings settings, List<Vector3> stamps, bool mayCreate)
        {
            float brushRadius = settings.GetRadius();
            List<Heightmap> touched = new List<Heightmap>();
            List<Heightmap> found = new List<Heightmap>();

            foreach (Vector3 stamp in stamps)
            {
                found.Clear();
                Heightmap.FindHeightmap(stamp, brushRadius, found);

                foreach (Heightmap heightmap in found)
                {
                    if (!touched.Contains(heightmap))
                        touched.Add(heightmap);
                }
            }

            foreach (Heightmap heightmap in touched)
            {
                TerrainComp comp = mayCreate ? heightmap.GetAndCreateTerrainCompiler() : TerrainComp.FindTerrainCompiler(heightmap.transform.position);

                if (comp == null || !comp.m_nview.IsValid() || !comp.IsOwner())
                    continue;

                ZDO zdo = comp.m_nview.GetZDO();
                List<ZDOID> applied = ReadIds(zdo, s_appliedEditsHash);

                if (applied.Contains(markerId))
                    continue;

                // The same stamps in the same order as before, each only on the pieces it reaches.
                foreach (Vector3 stamp in stamps)
                {
                    found.Clear();
                    Heightmap.FindHeightmap(stamp, brushRadius, found);

                    if (found.Contains(heightmap))
                        comp.DoOperation(stamp, Vector3.zero, settings);
                }

                applied.Add(markerId);
                WriteIds(zdo, s_appliedEditsHash, applied);
            }
        }

        /// <summary>
        /// Resets, to the world seed, every piece of terrain within the radius that this game owns and hasn't reset
        /// for this marker yet. True when this game reset something.
        /// </summary>
        public static bool ResetOwnedParts(ZDOID markerId, Vector3 worldPos, float radius)
        {
            bool resetAny = false;
            List<Heightmap> heightmaps = new List<Heightmap>();
            Heightmap.FindHeightmap(worldPos, radius, heightmaps);

            foreach (Heightmap heightmap in heightmaps)
            {
                // No TerrainComp: that piece was never changed, nothing to reset.
                TerrainComp comp = TerrainComp.FindTerrainCompiler(heightmap.transform.position);

                if (comp == null || !comp.m_nview.IsValid() || !comp.IsOwner())
                    continue;

                ZDO zdo = comp.m_nview.GetZDO();
                List<ZDOID> reset = ReadIds(zdo, s_resetEditsHash);

                if (reset.Contains(markerId))
                    continue;

                ResetToSeed(heightmap, comp, worldPos, radius);

                List<ZDOID> applied = ReadIds(zdo, s_appliedEditsHash);

                if (applied.Remove(markerId))
                    WriteIds(zdo, s_appliedEditsHash, applied);

                reset.Add(markerId);

                if (reset.Count > MaxResetEntries)
                    reset.RemoveRange(0, reset.Count - MaxResetEntries);

                WriteIds(zdo, s_resetEditsHash, reset);
                resetAny = true;
            }

            if (resetAny && ClutterSystem.instance != null)
                ClutterSystem.instance.ResetGrass(worldPos, radius);

            return resetAny;
        }

        /// <summary>
        /// True once every piece of terrain within the radius was reset for this marker. Waits while part of the area
        /// isn't loaded here yet (ZNetScene.IsAreaReady), since a TerrainComp this game hasn't received can't be checked.
        /// </summary>
        public static bool IsResetDone(ZDOID markerId, Vector3 worldPos, float radius)
        {
            if (ZNetScene.instance == null || ZoneSystem.instance == null)
                return false;

            Vector2s min = ZoneSystem.GetZone(worldPos - new Vector3(radius, 0f, radius));
            Vector2s max = ZoneSystem.GetZone(worldPos + new Vector3(radius, 0f, radius));

            for (int x = min.x; x <= max.x; x++)
            {
                for (int y = min.y; y <= max.y; y++)
                {
                    if (!ZNetScene.instance.IsAreaReady(ZoneSystem.GetZonePos(new Vector2s(x, y))))
                        return false;
                }
            }

            List<Heightmap> heightmaps = new List<Heightmap>();
            Heightmap.FindHeightmap(worldPos, radius, heightmaps);

            foreach (Heightmap heightmap in heightmaps)
            {
                TerrainComp comp = TerrainComp.FindTerrainCompiler(heightmap.transform.position);

                if (comp == null || !comp.m_nview.IsValid())
                    continue;

                if (!ReadIds(comp.m_nview.GetZDO(), s_resetEditsHash).Contains(markerId))
                    return false;
            }

            return true;
        }

        private static List<ZDOID> ReadIds(ZDO zdo, int hash)
        {
            List<ZDOID> ids = new List<ZDOID>();
            byte[] data = zdo.GetByteArray(hash);

            if (data == null)
                return ids;

            ZPackage pkg = new ZPackage(data);
            int count = pkg.ReadInt();

            for (int i = 0; i < count; i++)
                ids.Add(pkg.ReadZDOID());

            return ids;
        }

        private static void WriteIds(ZDO zdo, int hash, List<ZDOID> ids)
        {
            ZPackage pkg = new ZPackage();
            pkg.Write(ids.Count);

            foreach (ZDOID id in ids)
                pkg.Write(id);

            zdo.Set(hash, pkg.GetArray());
        }

        // Owner only: the caller checked comp.IsOwner(), so Save() writes it for everyone.
        private static void ResetToSeed(Heightmap heightmap, TerrainComp comp, Vector3 worldPos, float radius)
        {
            heightmap.WorldToVertex(worldPos, out int cx, out int cy);

            float   numVerts = radius / heightmap.m_scale;
            int     range    = Mathf.CeilToInt(numVerts);
            int     width    = comp.m_width + 1;
            Vector2 center   = new Vector2(cx, cy);

            for (int y = cy - range; y <= cy + range; y++)
            {
                for (int x = cx - range; x <= cx + range; x++)
                {
                    if (x < 0 || y < 0 || x >= width || y >= width)
                        continue;

                    if (Vector2.Distance(center, new Vector2(x, y)) > numVerts)
                        continue;

                    int idx = y * width + x;

                    comp.m_levelDelta[idx]     = 0f;
                    comp.m_smoothDelta[idx]    = 0f;
                    comp.m_modifiedHeight[idx] = false;
                    comp.m_modifiedPaint[idx]  = false;
                    comp.m_paintMask[idx]      = Color.black;
                }
            }

            comp.Save();
            heightmap.Poke();
        }

        private static TerrainOp.Settings BuildSettings(TerrainEditData data)
        {
            return new TerrainOp.Settings
            {
                m_level            = data.level,
                m_levelOffset      = data.levelOffset,
                m_levelRadius      = data.levelRadius,
                m_square           = data.levelSquare,

                m_raise            = data.raise,
                m_raiseDelta       = data.raiseDelta,
                m_raisePower       = data.raisePower,
                m_raiseRadius      = data.raiseRadius,

                m_smooth           = data.smooth,
                m_smoothRadius     = data.smoothRadius,
                m_smoothPower      = data.smoothPower,

                m_paintCleared     = data.paintClear,
                m_paintHeightCheck = data.paintHeightCheck,
                m_paintRadius      = data.paintRadius,
                m_paintType        = ParsePaintType(data.paintType),
            };
        }

        private static TerrainModifier.PaintType ParsePaintType(string value)
        {
            if (System.Enum.TryParse(value, ignoreCase: true, out TerrainModifier.PaintType result))
                return result;

            Jotunn.Logger.LogWarning($"TerrainEditHelper: Unknown paint type '{value}', defaulting to Dirt.");
            return TerrainModifier.PaintType.Dirt;
        }

        private static void SpawnEffects(Vector3 pos)
        {
            Quaternion rot = Quaternion.identity;

            GameObject vfx = PrefabManager.Instance.GetPrefab("vfx_Place_digg");
            if (vfx != null)
                Object.Instantiate(vfx, pos, rot);

            GameObject sfx = PrefabManager.Instance.GetPrefab("sfx_rock_destroyed");
            if (sfx != null)
                Object.Instantiate(sfx, pos, rot);
        }
    }
}