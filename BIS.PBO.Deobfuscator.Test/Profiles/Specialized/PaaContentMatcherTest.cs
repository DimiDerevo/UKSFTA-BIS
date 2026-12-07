using System;
using System.Collections.Generic;
using Xunit;
using BIS.PBO.Deobfuscator.Profiles.Specialized;

namespace BIS.PBO.Deobfuscator.Test.Profiles.Specialized
{
    public class PaaContentMatcherTest
    {
        [Fact]
        public void ComputeBlockSignature_IgnoresRgbInsideTransparentPixels()
        {
            const int w = 8, h = 8;
            var pxA = new byte[w * h * 4];
            var pxB = new byte[w * h * 4];

            // Fill with alpha=0 but completely different RGB values
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                pxA[o] = 10; pxA[o + 1] = 20; pxA[o + 2] = 30; pxA[o + 3] = 0;
                pxB[o] = 200; pxB[o + 1] = 220; pxB[o + 2] = 240; pxB[o + 3] = 0;
            }

            var sigA = PaaContentMatcher.ComputeBlockSignature(pxA, w, h, 4);
            var sigB = PaaContentMatcher.ComputeBlockSignature(pxB, w, h, 4);

            Assert.All(sigA, v => Assert.Equal(0f, v));
            Assert.Equal(sigA, sigB);
        }

        [Fact]
        public void PearsonCorrelation_UniformImage_ReturnsZero()
        {
            var flat = new float[] { 128f, 128f, 128f, 128f };
            var other = new float[] { 10f, 50f, 90f, 130f };

            Assert.Equal(0d, PaaContentMatcher.PearsonCorrelation(flat, other));
        }

        [Fact]
        public void PearsonCorrelation_ScaledLayout_ReturnsHighScore()
        {
            var a = new float[] { 10f, 20f, 80f, 40f, 100f, 5f, 60f, 15f };
            var b = new float[] { 20f, 40f, 160f, 80f, 200f, 10f, 120f, 30f };

            double corr = PaaContentMatcher.PearsonCorrelation(a, b);
            Assert.True(corr > 0.95, $"Expected correlation > 0.95, got {corr}");
        }

        [Theory]
        [InlineData("data/preview/mags/fde_ca.paa", new[] { "data/preview/mags/fde_ca.paa", "data/preview/mags/fde_2_ca.paa" }, "data/preview/mags/fde_3_ca.paa")]
        [InlineData("data/base/vest_nohq.paa", new[] { "data/base/vest_nohq.paa" }, "data/base/vest_2_nohq.paa")]
        [InlineData("data/patch/patch.paa", new[] { "data/patch/patch.paa" }, "data/patch/patch_2.paa")]
        [InlineData("data/preview/mags/_ca.paa", new[] { "data/preview/mags/_ca.paa" }, "data/preview/mags/_ca_2.paa")]
        public void GetUniqueName_PreservesArmaTextureTypeSuffix(string desired, string[] existing, string expected)
        {
            var used = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            var actual = PaaContentMatcher.GetUniqueName(desired, used);
            Assert.Equal(expected, actual);
        }
    }
}
