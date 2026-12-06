using System;
using System.Collections.Generic;
using UnityEngine;

namespace Eloise.Grass
{
    [Serializable]
    public sealed class GrassGradientEntry
    {
        public string name = "Grass colour";
        public Gradient gradient = new Gradient();
        [Min(0)] public float weight = 1;
    }

    [CreateAssetMenu(menuName = "Eloise/Grass/Style")]
    public sealed class GrassStyle : ScriptableObject
    {
        [Header("Sprite and colour")]
        public Shader shader;
        public Texture2D sprite;
        [Range(.05f, .95f)] public float alphaCutoff = .65f;
        [HideInInspector]
        public Gradient rootToTip = DefaultGradient();
        public List<GrassGradientEntry> gradients = new List<GrassGradientEntry>();
        [SerializeField, HideInInspector] bool gradientsInitialized;
        [Range(0, .5f)] public float tintVariation = .14f;
        [Min(.1f)] public float colourPatchSize = 3;
        [Header("Size in metres")]
        public Vector2 width = new Vector2(.18f, .32f);
        public Vector2 height = new Vector2(.2f, .4f);
        [Range(0, .08f)] public float groundInset = .015f;
        [Header("Soft lighting")]
        [Range(0, 1)] public float lightingStrength = .45f;
        public bool receiveShadows = true;
        [Header("Wind")]
        public Vector2 windDirection = new Vector2(1, .35f);
        [Range(0, .3f)] public float windAmplitude = .045f;
        [Min(0)] public float windSpeed = 1.2f;
        [Min(.1f)] public float windWavelength = 3;
        [Header("Distance and quality")]
        [Min(0)] public float thinningStart = 20;
        [Min(1)] public float thinningEnd = 45;
        [Min(1)] public float drawDistance = 60;
        [Range(.05f, 1)] public float distantDensity = .25f;
        [Range(.05f, 1)] public float densityScale = 1;
        [Header("Interaction")]
        [Range(0, 1)] public float bendStrength = .8f;
        [Range(.1f, 2)] public float recoverySeconds = 1;

        public int Revision { get; private set; }
        public float MaxWidth => Mathf.Max(.01f, Mathf.Max(width.x, width.y));
        public float MaxHeight => Mathf.Max(.01f, Mathf.Max(height.x, height.y));
        public void Invalidate() { Revision++; }
        void OnValidate() { Invalidate(); }
        void OnEnable()
        {
            // Old assets have no palette. Copy their authored gradient without dirtying the asset.
            if (gradientsInitialized) return;
            if (gradients == null) gradients = new List<GrassGradientEntry>();
            if (gradients.Count == 0)
            {
                var source = rootToTip ?? DefaultGradient();
                var copy = new Gradient { mode = source.mode, colorSpace = source.colorSpace };
                copy.SetKeys(source.colorKeys, source.alphaKeys);
                gradients.Add(new GrassGradientEntry { name = "Original", gradient = copy });
            }
            gradientsInitialized = true;
        }

        public static float UsableWeight(GrassGradientEntry entry) => entry != null && entry.gradient != null
            && !float.IsNaN(entry.weight) && !float.IsInfinity(entry.weight) ? Mathf.Max(0, entry.weight) : 0;

        public double TotalGradientWeight
        {
            get
            {
                double total = 0;
                if (gradients != null) foreach (var entry in gradients) total += UsableWeight(entry);
                return total;
            }
        }

        public float GradientPercentage(int index)
        {
            double total = TotalGradientWeight;
            return total > 0 && index >= 0 && index < gradients.Count
                ? (float)(100 * UsableWeight(gradients[index]) / total) : 0;
        }

        // x: cumulative probability, y: Fixed mode. Rows retain list order, including disabled entries.
        public void BuildGradientPalette(out Gradient[] colours, out Vector4[] settings)
        {
            double total = TotalGradientWeight;
            int count = total > 0 ? gradients.Count : 1;
            colours = new Gradient[count]; settings = new Vector4[count];
            double cumulative = 0;
            for (int i = 0; i < count; i++)
            {
                var entry = total > 0 ? gradients[i] : null;
                colours[i] = entry?.gradient ?? rootToTip ?? DefaultGradient();
                cumulative += total > 0 ? UsableWeight(entry) / total : 1;
                settings[i] = new Vector4((float)cumulative, colours[i].mode == GradientMode.Fixed ? 1 : 0, 0, 0);
            }
            settings[count - 1].x = 1;
        }
        static Gradient DefaultGradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(new[] {
                new GradientColorKey(new Color(.43f, .57f, .32f), 0),
                new GradientColorKey(new Color(.29f, .48f, .19f), .35f),
                new GradientColorKey(new Color(.68f, .78f, .36f), 1)
            }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
            return gradient;
        }
    }
}
