using System;
using System.IO;
using System.Linq;
using BIS.Core.Math;
using Xunit;

namespace BIS.RTM.Test
{
    public class RtmTest
    {
        [Fact]
        public void Constructor_InvalidSignature_ThrowsFormatException()
        {
            using var ms = new MemoryStream();
            var writer = new BIS.Core.Streams.BinaryWriterEx(ms);
            writer.WriteAscii("INVALID!", 8);
            writer.Flush();
            ms.Position = 0;

            Assert.Throws<FormatException>(() => new RTM(ms));
        }

        [Fact]
        public void Constructor_EmptyStream_Throws()
        {
            using var ms = new MemoryStream();
            Assert.ThrowsAny<Exception>(() => new RTM(ms));
        }

        [Fact]
        public void Constructor_PartialSignature_Throws()
        {
            using var ms = new MemoryStream();
            var writer = new System.IO.BinaryWriter(ms);
            writer.Write("RTM_"u8);
            writer.Flush();
            ms.Position = 0;

            Assert.ThrowsAny<Exception>(() => new RTM(ms));
        }

        [Fact]
        public void Constructor_ValidMinimal_CreatesInstance()
        {
            using var ms = new MemoryStream();
            var writer = new BIS.Core.Streams.BinaryWriterEx(ms);
            writer.WriteAscii("RTM_0101", 8);
            writer.Write(0.0f); // displacement.x
            writer.Write(0.0f); // displacement.y
            writer.Write(0.0f); // displacement.z
            writer.Write(0);    // 0 frames
            writer.Write(0);    // 0 bones
            writer.Flush();
            ms.Position = 0;

            var rtm = new RTM(ms);
            Assert.NotNull(rtm);
            Assert.Empty(rtm.BoneNames);
            Assert.Empty(rtm.FrameTimes);
        }

        [Fact]
        public void WriteToFile_Roundtrip_PreservesData()
        {
            // Build a minimal RTM with 2 bones and 1 frame
            using var ms = new MemoryStream();
            var writer = new BIS.Core.Streams.BinaryWriterEx(ms);
            writer.WriteAscii("RTM_0101", 8);

            // Displacement (Vector3P = 3 floats)
            writer.Write(1.0f); // x
            writer.Write(2.0f); // y
            writer.Write(3.0f); // z

            writer.Write(1);    // 1 frame
            writer.Write(2);    // 2 bones

            // Bone names (32 bytes each, null-padded)
            writer.WriteAscii("bone_a", 32);
            writer.WriteAscii("bone_b", 32);

            // Frame 0
            writer.Write(0.0f); // frame time

            // Frame 0, bone_a: 4x4 transform matrix (16 floats)
            for (int i = 0; i < 16; i++)
                writer.Write((float)i);
            writer.WriteAscii("bone_a", 32); // redundant bone name

            // Frame 0, bone_b: 4x4 transform matrix (16 floats)
            for (int i = 0; i < 16; i++)
                writer.Write((float)(i + 16));
            writer.WriteAscii("bone_b", 32); // redundant bone name

            writer.Flush();

            // Read RTM from constructed binary
            ms.Position = 0;
            var rtm = new RTM(ms);
            Assert.NotNull(rtm);
            Assert.Equal(2, rtm.BoneNames.Length);
            Assert.Equal("bone_a", rtm.BoneNames[0].TrimEnd('\0'));
            Assert.Equal("bone_b", rtm.BoneNames[1].TrimEnd('\0'));
            Assert.Single(rtm.FrameTimes);
            Assert.Equal(1, rtm.FrameTransforms.GetLength(0));
            Assert.Equal(2, rtm.FrameTransforms.GetLength(1));

            // Write to temp file
            var tempPath = Path.GetTempFileName() + ".rtm";
            try
            {
                rtm.WriteToFile(tempPath);
                Assert.True(File.Exists(tempPath));

                // Read it back
                var rtm2 = new RTM(tempPath);
                Assert.Equal(rtm.BoneNames.Length, rtm2.BoneNames.Length);
                Assert.Equal(rtm.BoneNames[0].TrimEnd('\0'), rtm2.BoneNames[0].TrimEnd('\0'));
                Assert.Equal(rtm.BoneNames[1].TrimEnd('\0'), rtm2.BoneNames[1].TrimEnd('\0'));
                Assert.Equal(rtm.FrameTimes.Length, rtm2.FrameTimes.Length);
                Assert.Equal(rtm.FrameTimes[0], rtm2.FrameTimes[0]);
                Assert.Equal(rtm.Displacement.X, rtm2.Displacement.X);
                Assert.Equal(rtm.Displacement.Y, rtm2.Displacement.Y);
                Assert.Equal(rtm.Displacement.Z, rtm2.Displacement.Z);

                // Verify frame transform data
                for (int b = 0; b < 2; b++)
                {
                    var expected = rtm.FrameTransforms[0, b].Matrix;
                    var actual = rtm2.FrameTransforms[0, b].Matrix;
                    Assert.Equal(expected, actual);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        [Fact]
        public void WriteToFile_EmptyAnimation_Roundtrips()
        {
            using var ms = new MemoryStream();
            var writer = new BIS.Core.Streams.BinaryWriterEx(ms);
            writer.WriteAscii("RTM_0101", 8);
            writer.Write(0.0f); writer.Write(0.0f); writer.Write(0.0f); // displacement
            writer.Write(0); // 0 frames
            writer.Write(0); // 0 bones
            writer.Flush();
            ms.Position = 0;

            var rtm = new RTM(ms);
            var tempPath = Path.GetTempFileName() + ".rtm";
            try
            {
                rtm.WriteToFile(tempPath);
                var rtm2 = new RTM(tempPath);
                Assert.Empty(rtm2.BoneNames);
                Assert.Empty(rtm2.FrameTimes);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }

        [Fact]
        public void MdatHeader_Roundtrip_PreservesMetaDataAndKeystones()
        {
            var rtm = new RTM(
                new Vector3P(0, 0, 1.5f),
                new[] { "pelvis", "spine" },
                new[] { 0f, 1f },
                new Matrix4P[,]
                {
                    { new Matrix4P(System.Numerics.Matrix4x4.Identity), new Matrix4P(System.Numerics.Matrix4x4.Identity) },
                    { new Matrix4P(System.Numerics.Matrix4x4.Identity), new Matrix4P(System.Numerics.Matrix4x4.Identity) },
                },
                new[] { new System.Collections.Generic.KeyValuePair<string, string>("walkcycles", "1") },
                new[] { (0.25f, "stepSound", "left"), (0.75f, "stepSound", "right") });

            using var ms = new MemoryStream();
            rtm.Write(ms);
            ms.Position = 0;

            var parsed = new RTM(ms);
            Assert.Single(parsed.MetaData);
            Assert.Equal("walkcycles", parsed.MetaData[0].Key);
            Assert.Equal("1", parsed.MetaData[0].Value);
            Assert.Equal(2, parsed.Keystones.Count);
            Assert.Equal("stepSound", parsed.Keystones[0].Name);
            Assert.Equal("left", parsed.Keystones[0].Value);
            Assert.Equal(2, parsed.FrameTimes.Length);
        }

        [Fact]
        public void SkeletonDefinition_ParseModelCfg_ParsesHierarchy()
        {
            const string cfg = @"
class CfgSkeletons
{
    class Default { skeletonInherit = """"; skeletonBones[] = {}; };
    class TestSkel: Default
    {
        skeletonBones[] =
        {
            ""root"", """",
            ""child"", ""root""
        };
    };
};";
            var skels = BIS.RTM.Conversion.SkeletonDefinition.ParseModelCfg(cfg);
            Assert.Single(skels);
            Assert.Equal("TestSkel", skels[0].Name);
            Assert.Equal(2, skels[0].Bones.Count);
            Assert.Equal(("child", "root"), skels[0].Bones[1]);
        }

        [Fact]
        public void Debinarizer_HierarchicalChainWithPivots_DoesNotStackPivotOffsets()
        {
            var bones = new (string Bone, string Parent)[]
            {
                ("root", ""),
                ("child", "root"),
                ("leaf", "child"),
            };
            var pivots = new System.Collections.Generic.Dictionary<string, Vector3P>(StringComparer.OrdinalIgnoreCase)
            {
                ["root"] = new Vector3P(0f, 0.1f, 0f),
                ["child"] = new Vector3P(0f, 0.5f, 0f),
                ["leaf"] = new Vector3P(0f, 1.0f, 0f),
            };
            var skeleton = new BIS.RTM.Conversion.SkeletonDefinition("TestSkel", bones, pivots);

            var rtmb = BuildSyntheticBmtr(
                reversed: false,
                step: new Vector3P(0f, 0f, 0f),
                boneNames: new[] { "root", "child", "leaf" },
                phaseTimes: new[] { 0f },
                transforms: new[]
                {
                    new[]
                    {
                        (System.Numerics.Quaternion.Identity, new Vector3P(0f, 0.9f, 0f)),
                        (System.Numerics.Quaternion.Identity, new Vector3P(0f, 0f, 0f)),
                        (System.Numerics.Quaternion.Identity, new Vector3P(0f, 0f, 0f)),
                    }
                });

            var rtm = BIS.RTM.Conversion.RtmDebinarizer.Convert(rtmb, skeleton);
            for (int b = 0; b < 3; b++)
            {
                var m = rtm.FrameTransforms[0, b].Matrix;
                Assert.InRange(m.M41, -1e-3f, 1e-3f);
                Assert.InRange(m.M42 - 0.9f, -1e-2f, 1e-2f);
                Assert.InRange(m.M43, -1e-3f, 1e-3f);
            }
        }

        [Fact]
        public void Debinarizer_ParentRotationAndReversedReflection_ComputesCorrectWorldMatrices()
        {
            var bones = new (string Bone, string Parent)[]
            {
                ("root", ""),
                ("child", "root"),
            };
            var skeleton = new BIS.RTM.Conversion.SkeletonDefinition("TestSkel", bones);

            // 90 deg rotation around Y in TransformP.ToLocalMatrix() convention
            var qRotY90 = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, MathF.PI / 2f);
            var rtmb = BuildSyntheticBmtr(
                reversed: true,
                step: new Vector3P(1.0f, 0f, 2.0f),
                boneNames: new[] { "root", "child" },
                phaseTimes: new[] { 0f },
                transforms: new[]
                {
                    new[]
                    {
                        (qRotY90, new Vector3P(0f, 1.0f, 0f)),
                        (System.Numerics.Quaternion.Identity, new Vector3P(1.0f, 0f, 0f)),
                    }
                });

            var rtm = BIS.RTM.Conversion.RtmDebinarizer.Convert(rtmb, skeleton);

            // Reversed negates Step.X and Step.Z
            Assert.Equal(-1.0f, rtm.Displacement.X, 3);
            Assert.Equal(0.0f, rtm.Displacement.Y, 3);
            Assert.Equal(-2.0f, rtm.Displacement.Z, 3);

            // Child world matrix = M_local(child) * M_world(root), then reversed reflection (X,Z negated -> M41, M43 negated)
            var mRoot = rtm.FrameTransforms[0, 0].Matrix;
            var mChild = rtm.FrameTransforms[0, 1].Matrix;

            // Determinant of 3x3 rotation block must stay +1 (proper rotation after double X/Z reflection)
            float detRoot =
                mRoot.M11 * (mRoot.M22 * mRoot.M33 - mRoot.M23 * mRoot.M32)
              - mRoot.M12 * (mRoot.M21 * mRoot.M33 - mRoot.M23 * mRoot.M31)
              + mRoot.M13 * (mRoot.M21 * mRoot.M32 - mRoot.M22 * mRoot.M31);
            Assert.InRange(detRoot - 1.0f, -1e-2f, 1e-2f);

            // Child local (1,0,0) rotated by root's Y+90deg in ToLocalMatrix() gives (0,0,+-1); Y remains +1.0
            Assert.InRange(mChild.M42 - 1.0f, -1e-2f, 1e-2f);
            Assert.InRange(MathF.Abs(mChild.M43) - 1.0f, -1e-2f, 1e-2f);
        }

        private static RTMB BuildSyntheticBmtr(
            bool reversed,
            Vector3P step,
            string[] boneNames,
            float[] phaseTimes,
            (System.Numerics.Quaternion Q, Vector3P T)[][] transforms)
        {
            using var ms = new MemoryStream();
            var w = new BIS.Core.Streams.BinaryWriterEx(ms);
            w.WriteAscii("BMTR", 4);
            w.Write(2); // Version 2: uncompressed arrays, no LZO
            w.Write(reversed);
            w.Write(step.X);
            w.Write(step.Y);
            w.Write(step.Z);
            w.Write(phaseTimes.Length); // nPhases
            w.Write(0); // PreloadCount
            w.Write(boneNames.Length); // nAnimatedBones

            w.Write(boneNames.Length);
            foreach (var b in boneNames)
                w.WriteAsciiz(b);

            w.Write(phaseTimes.Length);
            foreach (var t in phaseTimes)
                w.Write(t);

            for (int f = 0; f < phaseTimes.Length; f++)
            {
                w.Write(transforms[f].Length);
                foreach (var (q, t) in transforms[f])
                {
                    w.Write((short)Math.Round(q.X * 16384f));
                    w.Write((short)Math.Round(q.Y * 16384f));
                    w.Write((short)Math.Round(q.Z * 16384f));
                    w.Write((short)Math.Round(q.W * 16384f));
                    w.Write(BitConverter.HalfToUInt16Bits((Half)t.X));
                    w.Write(BitConverter.HalfToUInt16Bits((Half)t.Y));
                    w.Write(BitConverter.HalfToUInt16Bits((Half)t.Z));
                }
            }

            w.Flush();
            ms.Position = 0;
            return new RTMB(ms);
        }
    }
}
