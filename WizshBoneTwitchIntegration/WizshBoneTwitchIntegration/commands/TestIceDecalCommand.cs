using Jotunn.Entities;
using Jotunn.Managers;
using System;
using System.Collections.Generic;
using UnityEngine;
using WizshBoneTwitchIntegration.Components;
using WizshBoneTwitchIntegration.Helpers;

namespace WizshBoneTwitchIntegration.Commands
{
    // Temporary: tries out ground decals for the Slippery Ground effect. Only visible to the player who runs it.
    internal class TestIceDecalCommand : ConsoleCommand
    {
        public override string Name => "WBTITestIceDecal";

        public override string Help => "Place ice decals on the terrain around you and hide the grass under them. Usage: WBTITestIceDecal [texture, default ice_crack_01] [size, default 2] [spacing, default 1]. Running it again replaces the previous decals.";

        // Vanilla effect whose ground splats (ParticleDecal) are used as the base for the ice decals.
        private const string SourcePrefab = "vfx_neck_hit";

        private const float Radius = 5f;
        private const float Lifetime = 60f;
        private const float MinSpacing = 0.25f;

        private static readonly List<string> s_textures = new List<string>
        {
            "ice_crack_01",
            "icefloor_d",
            "Icelake_d",
            "IceShelves_d",
            "blackice_d",
        };

        private static GameObject s_current;
        private static Material s_currentMaterial;

        public override List<string> CommandOptionList()
        {
            return s_textures;
        }

        public override void Run(string[] args)
        {
            try
            {
                Player player = Player.m_localPlayer;

                if (player == null)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] {Name}: no local player.");
                    return;
                }

                string textureName = args.Length > 0 ? args[0] : s_textures[0];
                float size = args.Length > 1 && NumberHelper.TryParseFloat(args[1], out float parsedSize) && parsedSize > 0f ? parsedSize : 2f;
                float spacing = args.Length > 2 && NumberHelper.TryParseFloat(args[2], out float parsedSpacing) ? Mathf.Max(MinSpacing, parsedSpacing) : 1f;

                Texture2D texture = PrefabManager.Cache.GetPrefab<Texture2D>(textureName);

                if (texture == null)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] {Name}: texture '{textureName}' not found. Try: {string.Join(", ", s_textures)}");
                    return;
                }

                GameObject source = PrefabManager.Cache.GetPrefab<GameObject>(SourcePrefab);
                ParticleDecal sourceDecal = source != null ? source.GetComponentInChildren<ParticleDecal>(true) : null;

                if (sourceDecal == null || sourceDecal.m_decalSystem == null)
                {
                    Jotunn.Logger.LogWarning($"[WBTI] {Name}: '{SourcePrefab}' has no decal particle system.");
                    return;
                }

                Clear();

                s_current = UnityEngine.Object.Instantiate(sourceDecal.m_decalSystem.gameObject, player.transform.position, Quaternion.identity);
                s_current.name = "WBTI_TestIceDecal";
                ParticleSystem particles = s_current.GetComponent<ParticleSystem>();

                Setup(particles, texture, textureName);
                List<Vector3> points = Place(particles, player.transform.position, size, spacing);

                // The grass comes back when s_current is destroyed: after the lifetime, by a new run or on logout.
                s_current.AddComponent<GrassHider>().Setup(points, size / 2f);
                UnityEngine.Object.Destroy(s_current, Lifetime);
                UnityEngine.Object.Destroy(s_currentMaterial, Lifetime);

                Jotunn.Logger.LogWarning($"[WBTI] {Name}: placed {points.Count} decals, texture '{textureName}' ({texture.format}), size {size}, spacing {spacing}.");
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError($"[WBTI] {Name}: {e}");
            }
        }

        private static void Clear()
        {
            if (s_current != null)
                UnityEngine.Object.Destroy(s_current);

            if (s_currentMaterial != null)
                UnityEngine.Object.Destroy(s_currentMaterial);
        }

        private static void Setup(ParticleSystem particles, Texture2D texture, string textureName)
        {
            ParticleSystem.MainModule main = particles.main;
            main.loop = true;
            main.maxParticles = 5000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            // Exactly the requested size, instead of the splat's own growth.
            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = particles.sizeOverLifetime;
            sizeOverLifetime.enabled = false;

            Gradient fadeOut = new Gradient();
            fadeOut.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.9f), new GradientAlphaKey(0f, 1f) });

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime = particles.colorOverLifetime;
            colorOverLifetime.enabled = true;
            colorOverLifetime.color = new ParticleSystem.MinMaxGradient(fadeOut);

            ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
            // The default limits a particle to half the screen, which would shrink the decals close to the camera.
            renderer.maxParticleSize = 100f;

            // Null when the texture has no normal map: the shader then uses its flat default instead of the splat's.
            Texture2D normal = textureName.EndsWith("_d")
                ? PrefabManager.Cache.GetPrefab<Texture2D>(textureName.Substring(0, textureName.Length - 2) + "_n")
                : null;

            s_currentMaterial = new Material(renderer.sharedMaterial);
            s_currentMaterial.SetTexture("_MainTex", texture);
            s_currentMaterial.SetTexture("_NormalTex", normal);
            s_currentMaterial.SetColor("_Color", Color.white);
            renderer.sharedMaterial = s_currentMaterial;
        }

        // Returns where the decals were placed.
        private static List<Vector3> Place(ParticleSystem particles, Vector3 center, float size, float spacing)
        {
            int terrainMask = LayerMask.GetMask("terrain");
            int steps = Mathf.FloorToInt(Radius / spacing);
            List<Vector3> points = new List<Vector3>();

            for (int x = -steps; x <= steps; x++)
            {
                for (int z = -steps; z <= steps; z++)
                {
                    Vector3 offset = new Vector3(x * spacing, 0f, z * spacing);

                    if (offset.magnitude > Radius)
                        continue;

                    if (!Physics.Raycast(center + offset + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 40f, terrainMask))
                        continue;

                    Emit(particles, hit.point, hit.normal, size);
                    points.Add(hit.point);
                }
            }

            return points;
        }

        // Same rotation and velocity as vanilla's ParticleDecal.OnParticleCollision: the renderer also
        // passes the velocity to the decal shader.
        private static void Emit(ParticleSystem particles, Vector3 point, Vector3 normal, float size)
        {
            Vector3 rotation = Quaternion.LookRotation(normal).eulerAngles;
            rotation.x = 0f - rotation.x + 180f;
            rotation.y = 0f - rotation.y;
            rotation.z = UnityEngine.Random.Range(0, 360);

            ParticleSystem.EmitParams emitParams = default;
            emitParams.position = point;
            emitParams.rotation3D = rotation;
            emitParams.velocity = -normal * 0.001f;
            emitParams.startSize = size;
            emitParams.startLifetime = Lifetime;
            emitParams.startColor = Color.white;
            particles.Emit(emitParams, 1);
        }
    }
}
