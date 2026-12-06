using NUnit.Framework;
using UnityEngine;

namespace TerrainAuthoring.Tests
{
    public sealed class WaterProfileTests
    {
        [Test]
        public void FoamAndWaveSettingsPersistAndReachBothClampedMaterialPaths()
        {
            var profile = ScriptableObject.CreateInstance<WaterProfile>();
            var copy = ScriptableObject.CreateInstance<WaterProfile>();
            var material = WaterProfile.CreateDefaultMaterial();
            try
            {
                Assert.That(material.GetVector("_WaterFoamMotion"), Is.EqualTo(new Vector4(.4f, 1.5f, .2f, .5f)));
                Assert.That(material.GetVector("_WaterWaves"), Is.EqualTo(new Vector4(.08f, 3, .35f, 0)));
                profile.foamMotion = .8f; profile.foamScale = 2; profile.foamSpeed = .6f; profile.contactMaxDistance = .75f;
                profile.waveStrength = .2f; profile.waveLength = 5; profile.waveSpeed = .4f; profile.waveDirection = 90;
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(profile), copy);
                profile.ApplyTo(material); var properties = new MaterialPropertyBlock(); copy.ApplyTo(properties);
                Assert.That(material.GetVector("_WaterFoamMotion"), Is.EqualTo(new Vector4(.8f, 2, .6f, .75f)));
                Assert.That(properties.GetVector("_WaterFoamMotion"), Is.EqualTo(material.GetVector("_WaterFoamMotion")));
                Assert.That(material.GetVector("_WaterWaves"), Is.EqualTo(new Vector4(.2f, 5, .4f, 0)));
                Assert.That(properties.GetVector("_WaterWaves"), Is.EqualTo(material.GetVector("_WaterWaves")));
                Assert.That(properties.GetVector("_WaterWaveDirection").x, Is.EqualTo(0).Within(.00001f));
                Assert.That(properties.GetVector("_WaterWaveDirection").y, Is.EqualTo(1).Within(.00001f));
                copy.foamMotion = 2; copy.foamScale = -1; copy.foamSpeed = -1; copy.contactMaxDistance = -1;
                copy.waveStrength = 2; copy.waveLength = -1; copy.waveSpeed = -1; copy.ApplyTo(properties);
                Assert.That(properties.GetVector("_WaterFoamMotion"), Is.EqualTo(new Vector4(1, .01f, 0, 0)));
                Assert.That(properties.GetVector("_WaterWaves"), Is.EqualTo(new Vector4(.5f, .1f, 0, 0)));
                Assert.That(material.GetVector("_WaterWaves"), Is.EqualTo(new Vector4(.2f, 5, .4f, 0)), "Another profile must not mutate shared materials.");
            }
            finally { Object.DestroyImmediate(material); Object.DestroyImmediate(profile); Object.DestroyImmediate(copy); }
        }

        [Test]
        public void DistortionSettingsPersistAndReachBothMaterialPaths()
        {
            var profile = ScriptableObject.CreateInstance<WaterProfile>();
            var copy = ScriptableObject.CreateInstance<WaterProfile>();
            var material = WaterProfile.CreateDefaultMaterial();
            try
            {
                Assert.That(material.GetVector("_WaterDistortion"), Is.EqualTo(new Vector4(.65f, .18f, .008f, 0)), "Unassigned bodies need the same defaults as profiles.");
                profile.distortionScale = 1.7f; profile.distortionSpeed = .4f; profile.reflectionDistortion = .012f;
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(profile), copy);
                profile.ApplyTo(material);
                var properties = new MaterialPropertyBlock(); copy.ApplyTo(properties);
                var expected = new Vector4(1.7f, .4f, .012f, 0);
                Assert.That(material.GetVector("_WaterDistortion"), Is.EqualTo(expected));
                Assert.That(properties.GetVector("_WaterDistortion"), Is.EqualTo(expected));
                copy.distortionScale = -1; copy.distortionSpeed = -1; copy.reflectionDistortion = 1;
                copy.ApplyTo(properties);
                Assert.That(properties.GetVector("_WaterDistortion"), Is.EqualTo(new Vector4(.01f, 0, .03f, 0)));
                Assert.That(material.GetVector("_WaterDistortion"), Is.EqualTo(expected));
                copy.reflectionDistortion = 0; copy.refractionStrength = 0; copy.ApplyTo(properties);
                Assert.That(properties.GetVector("_WaterDistortion").z, Is.Zero);
                Assert.That(properties.GetVector("_WaterSurface").x, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(material); Object.DestroyImmediate(profile); Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void IndependentProfilesUseDrawPropertiesWithoutMutatingSharedExportMaterial()
        {
            var first = ScriptableObject.CreateInstance<WaterProfile>();
            var second = ScriptableObject.CreateInstance<WaterProfile>();
            var shared = WaterProfile.CreateDefaultMaterial();
            try
            {
                Assert.That(shared, Is.Not.Null, "Packaged water shader must be retained through Resources.");
                Color original = shared.GetColor("_ShallowColor");
                first.shallowColor = Color.red; second.shallowColor = Color.blue;
                var firstDraw = new MaterialPropertyBlock(); var secondDraw = new MaterialPropertyBlock();
                first.ApplyTo(firstDraw); second.ApplyTo(secondDraw);
                Assert.That(firstDraw.GetColor("_ShallowColor"), Is.EqualTo(Color.red));
                Assert.That(secondDraw.GetColor("_ShallowColor"), Is.EqualTo(Color.blue));
                Assert.That(shared.GetColor("_ShallowColor"), Is.EqualTo(original), "Per-instance appearance must not change a shared exported material.");
                Assert.That(shared.FindPass("Water surface"), Is.GreaterThanOrEqualTo(0));
            }
            finally
            {
                if (shared) Object.DestroyImmediate(shared);
                Object.DestroyImmediate(first); Object.DestroyImmediate(second);
            }
        }
        [Test]
        public void DrawSettingsClampFoamWidthAndKeepDepthControlsValid()
        {
            var profile = ScriptableObject.CreateInstance<WaterProfile>();
            try
            {
                profile.foamWidth = 100; profile.depthDistance = -1; profile.depthBands = 0;
                var properties = new MaterialPropertyBlock(); profile.ApplyTo(properties);
                var depth = properties.GetVector("_WaterDepth");
                Assert.That(depth.w, Is.EqualTo(8));
                Assert.That(depth.x, Is.GreaterThan(0));
                Assert.That(depth.y, Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(profile); }
        }

        [Test]
        public void HighlightVariationRoundTripsAndUsesIndependentClampedDrawProperties()
        {
            var profile = ScriptableObject.CreateInstance<WaterProfile>();
            var copy = ScriptableObject.CreateInstance<WaterProfile>();
            var material = WaterProfile.CreateDefaultMaterial();
            try
            {
                Assert.That(material.GetVector("_WaterGlintStyle").w, Is.EqualTo(.12f));
                Assert.That(profile.glintLengthSpeed, Is.EqualTo(.12f));
                profile.glintSpeed = .25f; profile.glintLengthSpeed = .73f;
                profile.glintLengthVariation = .8f; profile.glintLengthAnimation = .6f; profile.permanentGlintFraction = .3f;
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(profile), copy);
                profile.ApplyTo(material);
                var properties = new MaterialPropertyBlock(); copy.ApplyTo(properties);
                var expected = new Vector4(.8f, .6f, .3f, .73f);
                Assert.That(copy.glintLengthSpeed, Is.EqualTo(.73f));
                Assert.That(properties.GetVector("_WaterPattern").w, Is.EqualTo(.25f));
                Assert.That(material.GetVector("_WaterPattern").w, Is.EqualTo(.25f));
                Assert.That(properties.GetVector("_WaterGlintStyle"), Is.EqualTo(expected));
                Assert.That(material.GetVector("_WaterGlintStyle"), Is.EqualTo(expected));
                copy.glintSpeed = -1; copy.glintLengthSpeed = -1;
                copy.glintLengthVariation = -1; copy.glintLengthAnimation = 2; copy.permanentGlintFraction = 2;
                copy.ApplyTo(properties);
                Assert.That(properties.GetVector("_WaterGlintStyle"), Is.EqualTo(new Vector4(0, 1, 1, 0)));
                Assert.That(properties.GetVector("_WaterPattern").w, Is.Zero);
                Assert.That(material.GetVector("_WaterGlintStyle"), Is.EqualTo(expected), "Another profile's draw must not mutate the material");
                copy.ApplyTo(material);
                Assert.That(material.GetVector("_WaterGlintStyle").w, Is.Zero);
                Assert.That(material.GetVector("_WaterPattern").w, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(material); Object.DestroyImmediate(profile); Object.DestroyImmediate(copy);
            }
        }
    }
}
