using System;
using System.Collections.Generic;
using UnityEngine;

namespace WizshBoneTwitchIntegration.Components
{
    // Standalone reimplementation of the vanilla ShieldDomeImageEffect (the Ashlands
    // piece_shieldgenerator dome). Reuses the same shader but keeps its own registry so
    // it never needs a real ShieldGenerator and can give each registered dome its own color.
    // Domes are grouped by color and drawn in separate Blit passes, so same-colored domes
    // (the same "type") merge smoothly while different-colored domes never blend together.
    internal class TwitchShieldDomeEffect : MonoBehaviour
    {
        private struct DomeEntry
        {
            public Vector3 position;
            public float radius;
            public Color color;
            public float lastHitTime;
            public float breakStartTime;
            public float breakStartRadius;
        }

        private struct ShieldDomeData
        {
            public Vector3 position;
            public float radius;
            public float fuelFactor;
            public float lastHitTime;
        }

        private const int ShieldDomeStride = 24;

        // Tunable look - edit and rebuild to experiment. Defaults below are what the live
        // vanilla ShieldDomeImageEffect instance actually used in-game (confirmed via log),
        // except where noted as a code-level vanilla default (no in-scene override observed).
        private const int MaxSteps = 256;              // raymarch step count (vanilla computes this dynamically off graphics settings; 256 is just a safe high guess)
        private const float Smoothing = 0.25f;          // vanilla code default; how smoothly overlapping same-color domes blend into each other
        private const float DepthFadeDistance = 3f;     // vanilla code default; how quickly the dome fades in as the camera approaches it
        private const float EdgeGlowDistance = 1f;      // vanilla code default; width of the bright glow at the dome's silhouette edge
        private const float DrawDistance = 100f;        // vanilla code default; max raymarch distance
        private const float SurfaceDistance = 0.001f;   // vanilla code default; raymarch hit threshold (smaller = sharper but more expensive)
        private const float NormalBias = 0.1f;          // vanilla code default; offset used when estimating surface normals for lighting/refraction
        private const float RefractStrength = 1f;       // vanilla scene value; how strongly the background is bent/warped through the dome
        private const float NoiseSize = 15f;             // vanilla code default; world-space scale of the (non-curl) noise pattern
        private const float CurlSize = 16.5f;            // vanilla scene value (no code-level default); world-space scale of the curl-noise swirl pattern
        private const float CurlStrength = 0.2f;         // vanilla scene value (no code-level default); how strongly the curl noise distorts the surface

        // _NoiseSize/_CurlNoiseSize above are fixed world-space uniforms tuned for vanilla's
        // narrow 10-30m shield range. Our domes range much wider (a 3m Ward to a huge TimeStop
        // zone), so a fixed value reads as smooth/flat on small domes (pattern coarser than the
        // whole surface) - scale it with each dome's own radius, relative to vanilla's rough
        // midpoint, so the pattern keeps a consistent visual density regardless of absolute size.
        private const float ReferenceRadius = 20f;

        // How long a dome takes to shrink to nothing after BreakDome() is called.
        private const float BreakDuration = 0.6f;

        private static readonly int s_topLeft = Shader.PropertyToID("_TopLeft");
        private static readonly int s_topRight = Shader.PropertyToID("_TopRight");
        private static readonly int s_bottomLeft = Shader.PropertyToID("_BottomLeft");
        private static readonly int s_bottomRight = Shader.PropertyToID("_BottomRight");
        private static readonly int s_smoothing = Shader.PropertyToID("_Smoothing");
        private static readonly int s_depthFade = Shader.PropertyToID("_DepthFade");
        private static readonly int s_edgeGlow = Shader.PropertyToID("_EdgeGlow");
        private static readonly int s_drawDistance = Shader.PropertyToID("_DrawDistance");
        private static readonly int s_domeBuffer = Shader.PropertyToID("_DomeBuffer");
        private static readonly int s_domeCount = Shader.PropertyToID("_DomeCount");
        private static readonly int s_maxSteps = Shader.PropertyToID("_MaxSteps");
        private static readonly int s_surfaceDistance = Shader.PropertyToID("_SurfaceDistance");
        private static readonly int s_normalBias = Shader.PropertyToID("_NormalBias");
        private static readonly int s_refractStrength = Shader.PropertyToID("_RefractStrength");
        private static readonly int s_shieldColorGradient = Shader.PropertyToID("_ShieldColorGradient");
        private static readonly int s_shieldTime = Shader.PropertyToID("_ShieldTime");
        private static readonly int s_noiseTexture = Shader.PropertyToID("_NoiseTexture");
        private static readonly int s_curlNoiseTexture = Shader.PropertyToID("_CurlNoiseTexture");
        private static readonly int s_noiseSize = Shader.PropertyToID("_NoiseSize");
        private static readonly int s_curlNoiseSize = Shader.PropertyToID("_CurlNoiseSize");
        private static readonly int s_curlNoiseStrength = Shader.PropertyToID("_CurlNoiseStrength");

        private readonly Dictionary<object, DomeEntry> m_domes = new Dictionary<object, DomeEntry>();
        private readonly Dictionary<Color, Texture2D> m_colorTextures = new Dictionary<Color, Texture2D>();

        // Filled again every frame from m_domes, but kept as fields so a frame creates no new objects. Regrouping
        // every frame instead of only when m_domes changes: a time stop zone that follows a boat or tame calls
        // SetDome every frame anyway (TwitchTimeStopZone.LateUpdate). A color no longer in use keeps an empty list.
        private readonly Dictionary<Color, List<DomeEntry>> m_groups = new Dictionary<Color, List<DomeEntry>>();
        private readonly List<Color> m_groupOrder = new List<Color>();
        private ShieldDomeData[] m_uploadData = new ShieldDomeData[0];

        // One buffer per color, each exactly its group's size and only made again when that size changes (as vanilla
        // ShieldDomeImageEffect.PrepareComputeBuffer does). Exact size because the shader is given _DomeCount, and
        // whether it would cope with a larger buffer can't be checked in the compiled shader.
        private readonly Dictionary<Color, ComputeBuffer> m_buffers = new Dictionary<Color, ComputeBuffer>();

        private Camera m_cam;
        private Material m_material;

        // Only the actual noise texture assets are pulled from the live vanilla instance -
        // there's no shipping our own, and they're not simple values to "play with" like the
        // constants above.
        private Texture2D m_noiseTexture;
        private Texture3D m_curlNoiseTexture;

        private bool m_copiedVanillaTextures;

        public void Awake()
        {
            try
            {
                m_cam = GetComponent<Camera>();
                m_material = new Material(Shader.Find("Hidden/ShieldDomePass"));
                enabled = false;
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchShieldDomeEffect.Awake failed: " + e);
            }
        }

        // The noise textures are plain public fields with no runtime setter, so a one-shot
        // copy would be enough in theory - but retrying here every frame until it succeeds
        // sidesteps any Awake-order/lookup timing issue (e.g. the vanilla component's
        // GameObject being inactive at the moment we first looked) instead of silently
        // keeping them null.
        private void RefreshVanillaTextures()
        {
            if (m_copiedVanillaTextures)
                return;

            ShieldDomeImageEffect vanilla = UnityEngine.Object.FindFirstObjectByType<ShieldDomeImageEffect>(FindObjectsInactive.Include);
            if (vanilla == null)
                return;

            m_noiseTexture = vanilla.m_noiseTexture;
            m_curlNoiseTexture = vanilla.m_curlNoiseTexture;

            m_copiedVanillaTextures = true;
        }

        public void SetDome(object key, Vector3 position, float radius, Color color, float lastHitTime = -1000f)
        {
            m_domes[key] = new DomeEntry { position = position, radius = radius, color = color, lastHitTime = lastHitTime, breakStartTime = -1f };
            enabled = true;
        }

        public void RemoveDome(object key)
        {
            if (m_domes.Remove(key))
                enabled = m_domes.Count > 0;
        }

        // Starts a shrink-and-flash break animation instead of removing the dome immediately;
        // the entry is actually removed once the animation finishes in OnRenderImage.
        public void BreakDome(object key)
        {
            if (!m_domes.TryGetValue(key, out DomeEntry entry))
                return;

            entry.breakStartTime = Time.time;
            entry.breakStartRadius = entry.radius;
            entry.lastHitTime = Time.time;
            m_domes[key] = entry;
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            try
            {
                AdvanceBreakingDomes();

                if (m_domes.Count == 0)
                {
                    Graphics.Blit(src, dest);
                    enabled = false;
                    return;
                }

                if (m_cam == null)
                    m_cam = GetComponent<Camera>();

                RefreshVanillaTextures();

                m_material.SetVector(s_topLeft, m_cam.ViewportPointToRay(new Vector3(0f, 1f, 0f)).direction);
                m_material.SetVector(s_topRight, m_cam.ViewportPointToRay(new Vector3(1f, 1f, 0f)).direction);
                m_material.SetVector(s_bottomLeft, m_cam.ViewportPointToRay(new Vector3(0f, 0f, 0f)).direction);
                m_material.SetVector(s_bottomRight, m_cam.ViewportPointToRay(new Vector3(1f, 0f, 0f)).direction);
                m_material.SetFloat(s_smoothing, Smoothing);
                m_material.SetFloat(s_depthFade, DepthFadeDistance);
                m_material.SetFloat(s_edgeGlow, EdgeGlowDistance);
                m_material.SetFloat(s_drawDistance, DrawDistance);
                m_material.SetFloat(s_shieldTime, Time.time);
                m_material.SetTexture(s_noiseTexture, m_noiseTexture);
                m_material.SetTexture(s_curlNoiseTexture, m_curlNoiseTexture);
                m_material.SetFloat(s_curlNoiseStrength, CurlStrength);
                m_material.SetInt(s_maxSteps, MaxSteps);
                m_material.SetFloat(s_surfaceDistance, SurfaceDistance);
                m_material.SetFloat(s_normalBias, NormalBias);
                m_material.SetFloat(s_refractStrength, RefractStrength);

                GroupDomesByColor();

                RenderTexture current = src;
                for (int i = 0; i < m_groupOrder.Count; i++)
                {
                    Color color = m_groupOrder[i];
                    List<DomeEntry> group = m_groups[color];
                    bool isLast = i == m_groupOrder.Count - 1;
                    RenderTexture target = isLast ? dest : RenderTexture.GetTemporary(src.width, src.height, src.depth, src.format);

                    m_material.SetTexture(s_shieldColorGradient, GetColorTexture(color));
                    m_material.SetBuffer(s_domeBuffer, UploadBuffer(color, group));
                    m_material.SetInt(s_domeCount, group.Count);

                    float radiusScale = group[0].radius / ReferenceRadius;
                    m_material.SetFloat(s_noiseSize, NoiseSize * radiusScale);
                    m_material.SetFloat(s_curlNoiseSize, CurlSize * radiusScale);

                    Graphics.Blit(current, target, m_material, 0);

                    if (current != src)
                        RenderTexture.ReleaseTemporary(current);

                    current = target;
                }
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchShieldDomeEffect.OnRenderImage failed: " + e);
                Graphics.Blit(src, dest);
            }
        }

        // Shrinks breaking domes towards radius 0 and removes them once their break
        // animation finishes. No-op for domes that aren't breaking (breakStartTime < 0).
        private void AdvanceBreakingDomes()
        {
            List<object> finished = null;
            List<KeyValuePair<object, DomeEntry>> updates = null;

            // Only read m_domes while enumerating it - even an overwrite of an existing key's
            // value bumps Dictionary's modification version on .NET Framework/Mono, which throws
            // "Collection was modified" here and gets swallowed by OnRenderImage's catch-all,
            // silently skipping rendering (every dome, not just the breaking one) for that frame.
            foreach (KeyValuePair<object, DomeEntry> pair in m_domes)
            {
                DomeEntry entry = pair.Value;
                if (entry.breakStartTime < 0f)
                    continue;

                float elapsed = Time.time - entry.breakStartTime;
                if (elapsed >= BreakDuration)
                {
                    (finished ?? (finished = new List<object>())).Add(pair.Key);
                    continue;
                }

                entry.radius = Mathf.Lerp(entry.breakStartRadius, 0f, elapsed / BreakDuration);
                (updates ?? (updates = new List<KeyValuePair<object, DomeEntry>>())).Add(new KeyValuePair<object, DomeEntry>(pair.Key, entry));
            }

            if (updates != null)
            {
                foreach (KeyValuePair<object, DomeEntry> update in updates)
                    m_domes[update.Key] = update.Value;
            }

            if (finished != null)
            {
                foreach (object key in finished)
                    m_domes.Remove(key);
            }
        }

        // Fills m_groups with the domes per color and m_groupOrder with the colors that have any, in the order they
        // are first met in m_domes (the order the draw passes run in, as with the GroupBy this replaced).
        private void GroupDomesByColor()
        {
            foreach (List<DomeEntry> list in m_groups.Values)
                list.Clear();

            m_groupOrder.Clear();

            foreach (DomeEntry entry in m_domes.Values)
            {
                if (!m_groups.TryGetValue(entry.color, out List<DomeEntry> list))
                {
                    list = new List<DomeEntry>();
                    m_groups[entry.color] = list;
                }

                if (list.Count == 0)
                    m_groupOrder.Add(entry.color);

                list.Add(entry);
            }
        }

        // Writes one color's domes into that color's buffer and returns the buffer.
        private ComputeBuffer UploadBuffer(Color color, List<DomeEntry> group)
        {
            if (!m_buffers.TryGetValue(color, out ComputeBuffer buffer) || buffer.count != group.Count)
            {
                buffer?.Release();
                buffer = new ComputeBuffer(group.Count, ShieldDomeStride, ComputeBufferType.Structured);
                m_buffers[color] = buffer;
            }

            if (m_uploadData.Length < group.Count)
                m_uploadData = new ShieldDomeData[group.Count];

            ShieldDomeData[] data = m_uploadData;
            for (int i = 0; i < group.Count; i++)
            {
                data[i] = new ShieldDomeData
                {
                    position = group[i].position,
                    radius = group[i].radius,
                    // Confirmed inert in this raymarch reimplementation: doesn't affect
                    // distortion/swirl, and (tested) doesn't drive alpha/transparency either -
                    // the compiled shader appears to never read it for compositing.
                    fuelFactor = 1f,
                    lastHitTime = group[i].lastHitTime
                };
            }

            buffer.SetData(data, 0, 0, group.Count);
            return buffer;
        }

        private Texture2D GetColorTexture(Color color)
        {
            if (m_colorTextures.TryGetValue(color, out Texture2D texture))
                return texture;

            texture = new Texture2D(1, 1, TextureFormat.RGB24, false);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            m_colorTextures[color] = texture;
            return texture;
        }

        public void OnDestroy()
        {
            try
            {
                foreach (ComputeBuffer buffer in m_buffers.Values)
                    buffer?.Release();

                m_buffers.Clear();

                if (m_material != null)
                    UnityEngine.Object.Destroy(m_material);

                foreach (Texture2D texture in m_colorTextures.Values)
                {
                    if (texture != null)
                        UnityEngine.Object.Destroy(texture);
                }

                m_colorTextures.Clear();
            }
            catch (Exception e)
            {
                Jotunn.Logger.LogError("TwitchShieldDomeEffect.OnDestroy failed: " + e);
            }
        }
    }
}
