using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace PixelDemo.Rendering.Tests
{
    public sealed class WaterGlintGpuTests
    {
        Material material;
        Mesh mesh;

        [SetUp]
        public void SetUp()
        {
            material = new Material(Shader.Find("Hidden/PixelDemo/Tests/Water glints"));
            material.SetVector("_Pattern", new Vector4(1, 1, 1, .5f));
            material.SetFloat("_Clock", 1);
            mesh = new Mesh
            {
                vertices = new[] { new Vector3(-1,-1,0), new Vector3(1,-1,0), new Vector3(1,1,0), new Vector3(-1,1,0) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void FoamMotionStaysInsideWidthAndHonorsDisableFreezeAndStepping()
        {
            material.SetFloat("_OutputFoam", 1);
            material.SetVector("_FoamMotion", new Vector4(1, 1.5f, .2f, 0));
            material.SetFloat("_Clock", 0); var first = Capture(new Vector4(-4,-4,8,8), 64);
            material.SetFloat("_Clock", 3); var later = Capture(new Vector4(-4,-4,8,8), 64);
            float motion = 0;
            for (int i = 0; i < first.Length; i++)
            {
                Assert.That(first[i].r, Is.InRange(.299f, 1f));
                motion += Mathf.Abs(first[i].r - later[i].r);
            }
            Assert.That(motion / first.Length, Is.GreaterThan(.03f));
            material.SetVector("_FoamMotion", new Vector4(0, 1.5f, .2f, 0));
            foreach (var pixel in Capture(new Vector4(-4,-4,8,8), 32)) Assert.That(pixel.r, Is.EqualTo(1));
            foreach (float speed in new[] { 0f, .2f })
            {
                material.SetVector("_FoamMotion", new Vector4(1, 1.5f, speed, 0)); material.SetFloat("_AnimationRate", 8);
                material.SetFloat("_Clock", 0); first = Capture(new Vector4(-4,-4,8,8), 32);
                material.SetFloat("_Clock", speed == 0 ? 100 : .1f);
                Assert.That(Capture(new Vector4(-4,-4,8,8), 32), Is.EqualTo(first));
            }
        }

        [Test]
        public void WaveNormalsAreBoundedDirectionalAnimatedAndCanBeDisabledOrFrozen()
        {
            material.SetFloat("_OutputWaves", 1);
            material.SetVector("_Waves", new Vector4(.2f, 3, .35f, 0));
            material.SetVector("_WaveDirection", new Vector4(1, 0, 0, 0));
            material.SetFloat("_Clock", 0); var first = Capture(new Vector4(-4,-4,8,8), 64);
            material.SetFloat("_Clock", 2); var later = Capture(new Vector4(-4,-4,8,8), 64);
            float motion = 0;
            for (int i = 0; i < first.Length; i++)
            {
                Assert.That(new Vector2(first[i].r, first[i].g).magnitude, Is.LessThanOrEqualTo(.2001f));
                motion += Mathf.Abs(first[i].r - later[i].r) + Mathf.Abs(first[i].g - later[i].g);
            }
            Assert.That(motion / first.Length, Is.GreaterThan(.05f));
            material.SetVector("_WaveDirection", new Vector4(0, 1, 0, 0));
            var rotated = Capture(new Vector4(-4,-4,8,8), 64);
            float directionChange = 0;
            for (int i = 0; i < rotated.Length; i++) directionChange += Mathf.Abs(rotated[i].r - later[i].r);
            Assert.That(directionChange / rotated.Length, Is.GreaterThan(.05f));
            material.SetVector("_Waves", new Vector4(0, 3, .35f, 0));
            foreach (var pixel in Capture(new Vector4(-4,-4,8,8), 32)) Assert.That(new Vector2(pixel.r, pixel.g), Is.EqualTo(Vector2.zero));
            foreach (float speed in new[] { 0f, .35f })
            {
                material.SetVector("_Waves", new Vector4(.2f, 3, speed, 0)); material.SetFloat("_AnimationRate", 8);
                material.SetFloat("_Clock", 0); first = Capture(new Vector4(-4,-4,8,8), 32);
                material.SetFloat("_Clock", speed == 0 ? 100 : .1f);
                Assert.That(Capture(new Vector4(-4,-4,8,8), 32), Is.EqualTo(first));
            }
        }

        [Test]
        public void DistortionIsBoundedSpatiallyVariedAndAnimated()
        {
            material.SetFloat("_OutputDistortion", 1);
            material.SetVector("_Distortion", new Vector4(.65f, .18f, 0, 0));
            material.SetFloat("_Clock", 0);
            var first = Capture(new Vector4(-4, -4, 8, 8), 64);
            material.SetFloat("_Clock", 3);
            var later = Capture(new Vector4(-4, -4, 8, 8), 64);
            float variation = 0, motion = 0, discontinuity = 0;
            for (int i = 0; i < first.Length; i++)
            {
                Assert.That(first[i].r, Is.InRange(-1f, 1f));
                Assert.That(first[i].g, Is.InRange(-1f, 1f));
                variation += Mathf.Abs(first[i].r) + Mathf.Abs(first[i].g);
                motion += Mathf.Abs(first[i].r - later[i].r) + Mathf.Abs(first[i].g - later[i].g);
                if (i % 64 != 63) discontinuity = Mathf.Max(discontinuity, Mathf.Abs(first[i].r - first[i + 1].r), Mathf.Abs(first[i].g - first[i + 1].g));
            }
            Assert.That(variation / first.Length, Is.GreaterThan(.1f));
            Assert.That(motion / first.Length, Is.GreaterThan(.05f));
            Assert.That(discontinuity, Is.LessThan(.5f), "Noise must remain smooth across positive and negative world-grid boundaries.");
        }

        [Test]
        public void DistortionHonorsFreezeAndSteppedAnimation()
        {
            material.SetFloat("_OutputDistortion", 1);
            foreach (float speed in new[] { 0f, .18f })
            {
                material.SetVector("_Distortion", new Vector4(.65f, speed, 8, 0));
                material.SetFloat("_Clock", 0);
                var first = Capture(new Vector4(-4, -4, 8, 8), 32);
                material.SetFloat("_Clock", speed == 0 ? 100 : .1f);
                var unchanged = Capture(new Vector4(-4, -4, 8, 8), 32);
                Assert.That(unchanged, Is.EqualTo(first));
            }
        }

        [Test]
        public void CellBoundariesDoNotCreateGhostHighlights()
        {
            // Entire footprint lies between marks. The wrapped local coordinate
            // jumps at z=1, but that discontinuity must not widen a highlight.
            foreach (int size in new[] { 32, 64, 128 })
            foreach (float phase in new[] { 0f, .011f, .023f })
            {
                var pixels = Capture(new Vector4(.25f, .75f + phase, .5f, .5f), size);
                foreach (var pixel in pixels)
                    Assert.That(pixel.r, Is.LessThan(.001f), $"Ghost glint at the pattern seam ({size}px)");
            }
        }

        [Test]
        public void HighlightCentersRemainVisible()
        {
            int on = 0;
            foreach (var pixel in Capture(new Vector4(.4f, .49f, .2f, .02f), 32))
            {
                Assert.That(pixel.r == 0 || pixel.r == 1, Is.True, "Highlight pixels must have no partial coverage");
                if (pixel.r == 1) on++;
            }
            Assert.That(on, Is.EqualTo(32), "One complete, solid pixel row");
        }

        [Test]
        public void SubpixelCameraMovementPreservesHighlightCoverageAtFinalResolution()
        {
            const int internalSize = 16;
            foreach (int size in new[] { 128, 256 })
            {
                material.SetVector("_PixelScale", new Vector4((float)size / internalSize, (float)size / internalSize, 0, 0));
                for (int phase = 0; phase < 16; phase++)
                {
                    var pixels = Capture(new Vector4(.4f, -.5f + phase / 16f * (2f / internalSize), .2f, 2), size);
                    float energy = 0, peak = 0;
                    for (int y = 4; y < 12; y++)
                    {
                        // Match the pixel renderer's point downsample at pixel centers.
                        int sourceY = Mathf.FloorToInt((y + .5f) * size / internalSize);
                        float value = pixels[sourceY * size + size / 2].r;
                        energy += value; peak = Mathf.Max(peak, value);
                    }
                    foreach (var value in pixels) Assert.That(value.r == 0 || value.r == 1, Is.True, "No partially colored pixels");
                    Assert.That(peak, Is.EqualTo(1), $"A highlight vanished during movement ({size}px, phase {phase})");
                    Assert.That(energy, Is.EqualTo(1), $"Highlight size changed during movement ({size}px, phase {phase})");
                }
            }
        }

        [Test]
        public void UnresolvedPatternCellsAreOmitted()
        {
            material.SetVector("_PixelScale", new Vector4(4, 4, 0, 0));
            foreach (var pixel in Capture(new Vector4(0, 0, 8, 8), 32))
                Assert.That(pixel.r, Is.LessThan(.001f), "Distant subpixel cells must not sparkle");
        }

        [Test]
        public void LengthVariationProducesDifferentStableSizes()
        {
            material.SetVector("_GlintStyle", new Vector4(.8f, 0, 1, 0));
            var first = PatternCells(0); var later = PatternCells(10);
            float min = 1, max = 0;
            for (int i = 0; i < first.Length; i++)
            {
                Assert.That(later[i].r, Is.EqualTo(first[i].r), "Fixed size variation must not change over time");
                min = Mathf.Min(min, first[i].r); max = Mathf.Max(max, first[i].r);
            }
            Assert.That(max - min, Is.GreaterThan(.3f), "Individual highlights need visibly different lengths");
        }

        [Test]
        public void LengthAnimationHasIndependentPhasesAndKeepsPermanentMarksVisible()
        {
            material.SetVector("_GlintStyle", new Vector4(0, 1, 1, .5f));
            var first = PatternCells(0); var later = PatternCells(.5f);
            int growing = 0, shrinking = 0;
            for (int i = 0; i < first.Length; i++)
            {
                if (later[i].r > first[i].r + .01f) growing++;
                if (later[i].r < first[i].r - .01f) shrinking++;
                Assert.That(first[i].g, Is.EqualTo(1)); Assert.That(later[i].g, Is.EqualTo(1));
            }
            Assert.That(growing, Is.GreaterThan(8)); Assert.That(shrinking, Is.GreaterThan(8));
        }

        [Test]
        public void PermanentFractionMixesPersistentAndCyclingMarks()
        {
            material.SetVector("_GlintStyle", new Vector4(0, 0, .4f, 0));
            var alwaysOn = new bool[64]; var everOn = new bool[64];
            System.Array.Fill(alwaysOn, true);
            for (int frame = 0; frame <= 8; frame++)
            {
                var cells = PatternCells(frame * .25f);
                for (int i = 0; i < cells.Length; i++)
                {
                    Assert.That(cells[i].g == 0 || cells[i].g == 1, Is.True);
                    alwaysOn[i] &= cells[i].g == 1; everOn[i] |= cells[i].g == 1;
                }
            }
            int permanent = 0, cycling = 0;
            for (int i = 0; i < alwaysOn.Length; i++)
            {
                if (alwaysOn[i]) permanent++;
                else if (everOn[i]) cycling++;
            }
            Assert.That(permanent, Is.InRange(10, 45));
            Assert.That(cycling, Is.GreaterThan(10));
        }

        [Test]
        public void ZeroSpeedsFreezeLengthAndVisibility()
        {
            material.SetVector("_Pattern", new Vector4(1, 1, 1, 0));
            material.SetVector("_GlintStyle", new Vector4(.5f, 1, .4f, 0));
            var first = PatternCells(0); var later = PatternCells(100);
            for (int i = 0; i < first.Length; i++) Assert.That(later[i], Is.EqualTo(first[i]));
        }

        [TestCase(0f, 0f)]
        [TestCase(.5f, 0f)]
        [TestCase(0f, 1f)]
        [TestCase(.5f, 1f)]
        public void VisibilityAndLengthSpeedsAreIndependent(float cycleSpeed, float lengthSpeed)
        {
            material.SetVector("_Pattern", new Vector4(1, 1, 1, cycleSpeed));
            material.SetVector("_GlintStyle", new Vector4(.5f, 1, .4f, lengthSpeed));
            var first = PatternCells(0); var later = PatternCells(.5f);
            int lengthChanges = 0, visibilityChanges = 0;
            for (int i = 0; i < first.Length; i++)
            {
                if (Mathf.Abs(first[i].r - later[i].r) > .001f) lengthChanges++;
                if (first[i].g != later[i].g) visibilityChanges++;
            }
            if (lengthSpeed == 0) Assert.That(lengthChanges, Is.Zero);
            else Assert.That(lengthChanges, Is.GreaterThan(8));
            if (cycleSpeed == 0) Assert.That(visibilityChanges, Is.Zero);
            else Assert.That(visibilityChanges, Is.GreaterThan(8));

            // Changing either control at the same time must preserve the other channel.
            material.SetVector("_Pattern", new Vector4(1, 1, 1, 2));
            var fasterVisibility = PatternCells(.5f);
            material.SetVector("_Pattern", new Vector4(1, 1, 1, cycleSpeed));
            material.SetVector("_GlintStyle", new Vector4(.5f, 1, .4f, 2));
            var fasterLengths = PatternCells(.5f);
            for (int i = 0; i < later.Length; i++)
            {
                Assert.That(fasterVisibility[i].r, Is.EqualTo(later[i].r));
                Assert.That(fasterLengths[i].g, Is.EqualTo(later[i].g));
            }
        }

        [Test]
        public void IndependentHighlightSpeedsHonorAnimationRate()
        {
            material.SetVector("_Pattern", new Vector4(1, 1, 1, .5f));
            material.SetVector("_GlintStyle", new Vector4(.5f, 1, .4f, 1));
            material.SetFloat("_AnimationRate", 8);
            var first = PatternCells(0);
            Assert.That(PatternCells(.1f), Is.EqualTo(first));
            Assert.That(PatternCells(.5f), Is.Not.EqualTo(first));
        }

        [Test]
        public void CombinedVariationRetainsBinaryPixelColors()
        {
            material.SetVector("_GlintStyle", new Vector4(.8f, .9f, .5f, .5f));
            material.SetVector("_PixelScale", new Vector4(2, 2, 0, 0));
            foreach (float time in new[] { 0f, .5f, 1f })
            {
                material.SetFloat("_Clock", time);
                int on = 0;
                foreach (var pixel in Capture(new Vector4(0, 0, 8, 8), 128))
                {
                    Assert.That(pixel.r == 0 || pixel.r == 1, Is.True);
                    if (pixel.r == 1) on++;
                }
                Assert.That(on, Is.GreaterThan(10));
            }
        }

        [Test]
        public void ZeroDensityDisablesEvenPermanentMarks()
        {
            material.SetVector("_Pattern", new Vector4(0, 1, 1, .5f));
            material.SetVector("_GlintStyle", new Vector4(0, 0, 1, 0));
            foreach (var cell in PatternCells(0)) Assert.That(cell.g, Is.Zero);
        }

        Color[] PatternCells(float time)
        {
            material.SetFloat("_Clock", time); material.SetFloat("_OutputPattern", 1);
            var pixels = Capture(new Vector4(0, 0, 8, 8), 64);
            var cells = new Color[64];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++) cells[y * 8 + x] = pixels[(y * 8 + 4) * 64 + x * 8 + 4];
            return cells;
        }

        Color[] Capture(Vector4 worldRect, int size)
        {
            material.SetVector("_WorldRect", worldRect);
            material.SetFloat("_TargetSize", size);
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            var previous = RenderTexture.active;
            using var commands = new CommandBuffer();
            try
            {
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.clear);
                commands.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                commands.DrawMesh(mesh, Matrix4x4.identity, material);
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                image.Apply();
                return image.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
            }
        }
    }
}
