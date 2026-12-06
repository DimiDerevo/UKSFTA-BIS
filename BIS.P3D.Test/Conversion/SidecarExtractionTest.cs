using System;
using System.IO;
using System.Linq;
using BIS.Core.Config;
using BIS.Core.Math;
using BIS.Core.Streams;
using BIS.P3D.Conversion;
using BIS.P3D.MLOD;
using Xunit;
using Mlod = BIS.P3D.MLOD.MLOD;

namespace BIS.P3D.Test.Conversion
{
    public class SidecarExtractionTest
    {
        private static Point P(float x, float y, float z) => new(new Vector3P(x, y, z), PointFlags.NONE);

        private static Face MakeTri(int a, int b, int c, string tex, string mat) =>
            new(3, new[]
            {
                new Vertex(a, 0, 0, 0),
                new Vertex(b, 0, 1, 0),
                new Vertex(c, 0, 0, 1),
                new Vertex(0, 0, 0, 0)
            }, FaceFlags.DEFAULT, tex, mat);

        [Fact]
        public void ModelCfgBuilder_GetModelClassName_SanitizesSpecialChars()
        {
            Assert.Equal("my_rifle_v1_2_", ModelCfgBuilder.GetModelClassName("a/b/my rifle-v1(2).p3d"));
        }

        [Fact]
        public void AnimationTagg_ComputeDataSize_Matches12BytesPerPoint()
        {
            var pts = new[] { new Vector3P(0, 0, 0), new Vector3P(1, 2, 3), new Vector3P(4, 5, 6) };
            var tagg = new AnimationTagg(0.5f, pts);

            Assert.Equal(40u, tagg.DataSize);
            Assert.Equal(40u, tagg.ComputeDataSize());
        }

        [Fact]
        public void ODOL2MLOD_GeometryLod_PreservesMassTagg()
        {
            var points = new[] { P(0, 0, 0), P(1, 0, 0), P(0, 1, 0) };
            var normals = Enumerable.Repeat(new Vector3P(0, 0, 1), 3).ToArray();
            var faces = new[] { MakeTri(0, 1, 2, "", "") };
            var taggs = new Tagg[]
            {
                new MassTagg(new[] { 5f, 10f, 15f }),
                new EOFTagg()
            };
            var mlod = new Mlod(new[] { new P3DM_LOD(1e13f, points, normals, faces, taggs) });

            var odol = MLOD2ODOL.Convert(mlod);
            var back = ODOL2MLOD.Convert(odol);

            var massTagg = back.Lods[0].Taggs.OfType<MassTagg>().FirstOrDefault();
            Assert.NotNull(massTagg);
            Assert.Equal(3, massTagg!.Mass.Length);
            Assert.True(massTagg.Mass.Sum() > 0f);
        }

        [Fact]
        public void RvmatExtractor_Serialize_ProducesValidConfigText()
        {
            var points = new[] { P(0, 0, 0), P(1, 0, 0), P(0, 1, 0) };
            var normals = Enumerable.Repeat(new Vector3P(0, 0, 1), 3).ToArray();
            var faces = new[] { MakeTri(0, 1, 2, "mymod/data/wood_co.paa", "mymod/data/wood.rvmat") };
            var mlod = new Mlod(new[] { new P3DM_LOD(1f, points, normals, faces, new Tagg[] { new EOFTagg() }) });

            var odol = MLOD2ODOL.Convert(mlod);
            var mats = RvmatExtractor.CollectMaterials(odol);
            Assert.True(mats.ContainsKey("mymod/data/wood.rvmat"));

            var text = RvmatExtractor.Serialize(mats["mymod/data/wood.rvmat"]);
            Assert.Contains("PixelShaderID", text);
            Assert.Contains("VertexShaderID", text);
            Assert.Contains("emmisive[]", text);

            var tokens = ConfigTokenizer.Tokenize(text, "wood.rvmat").Where(t => t.Type != ConfigTokenType.Newline);
            var parsed = new ConfigParser().Parse(tokens);
            Assert.NotNull(parsed.Root);
        }

        [Fact]
        public void ModelCfgBuilder_Serialize_ProducesValidConfigText()
        {
            var points = new[] { P(0, 0, 0), P(1, 0, 0), P(0, 1, 0) };
            var normals = Enumerable.Repeat(new Vector3P(0, 0, 1), 3).ToArray();
            var faces = new[] { MakeTri(0, 1, 2, "t.paa", "") };
            var ptSel = new byte[] { 1, 1, 1 };
            var fSel = new byte[] { 1 };
            var mlod = new Mlod(new[]
            {
                new P3DM_LOD(1f, points, normals, faces, new Tagg[]
                {
                    new NamedSelectionTagg("camo", ptSel, fSel),
                    new EOFTagg()
                })
            });

            var odol = MLOD2ODOL.Convert(mlod);
            odol.Lods[0].NamedSelections = new[]
            {
                new BIS.P3D.ODOL.NamedSelection("camo", true, new[] { 0 })
            };

            // Verify ODOL2MLOD expands sectional selection onto faces/points
            var back = ODOL2MLOD.Convert(odol);
            var camoTagg = back.Lods[0].Taggs.OfType<NamedSelectionTagg>().FirstOrDefault(t => t.Name == "camo");
            Assert.NotNull(camoTagg);
            Assert.Contains((byte)1, camoTagg!.Faces);
            Assert.Contains((byte)1, camoTagg.Points);

            var builder = new ModelCfgBuilder();
            Assert.True(builder.Add("test-model(1).p3d", odol));
            var cfg = builder.ToConfigText();

            Assert.Contains("class CfgSkeletons", cfg);
            Assert.Contains("class CfgModels", cfg);
            Assert.Contains("class test_model_1_", cfg);
            Assert.Contains("\"camo\"", cfg);

            var tokens = ConfigTokenizer.Tokenize(cfg, "model.cfg").Where(t => t.Type != ConfigTokenType.Newline);
            var parsed = new ConfigParser().Parse(tokens);
            Assert.NotNull(parsed.Root);
        }

        [Fact]
        public void RvmatExtractor_Serialize_DecodesRenderFlags()
        {
            using var ms = new MemoryStream();
            var w = new BinaryWriterEx(ms);
            w.WriteAsciiz("test/glass.rvmat");
            w.Write(10u); // Version
            for (int c = 0; c < 6; c++) { w.Write(1f); w.Write(1f); w.Write(1f); w.Write(1f); }
            w.Write(10f); // SpecularPower
            w.Write(56u); // Glass pixel shader
            w.Write(17u); // Glass vertex shader
            w.Write(1u);  // MainLight = Sun
            w.Write(1u);  // FogMode = Fog
            w.WriteAsciiz(""); // SurfaceFile
            w.Write(2u);  // NRenderFlags
            w.Write((1u << 1) | (1u << 6)); // NoZWrite | AddBlend
            w.Write(0u);  // NStages
            w.Write(0u);  // NTexGens
            w.Write(0u);  // StageTI filter
            w.WriteAsciiz(""); // StageTI texture
            w.Write(0u);  // StageTI StageID
            w.Flush();
            ms.Position = 0;

            var mat = new BIS.P3D.ODOL.EmbeddedMaterial(new BinaryReaderEx(ms));
            var text = RvmatExtractor.Serialize(mat);
            Assert.Contains("renderFlags[] = {\"NoZWrite\", \"AddBlend\"};", text);
        }

        [Fact]
        public void ODOL2MLOD_GeometryLod_RestoresModelInfoProperties()
        {
            var points = new[] { P(0, 0, 0), P(1, 0, 0), P(0, 1, 0) };
            var normals = Enumerable.Repeat(new Vector3P(0, 0, 1), 3).ToArray();
            var faces = new[] { MakeTri(0, 1, 2, "", "") };
            var mlod = new Mlod(new[]
            {
                new P3DM_LOD(1e13f, points, normals, faces, new Tagg[]
                {
                    new PropertyTagg("autocenter", "0"),
                    new EOFTagg()
                })
            });

            var odol = MLOD2ODOL.Convert(mlod);
            var back = ODOL2MLOD.Convert(odol);
            var props = back.Lods[0].Taggs.OfType<PropertyTagg>().ToList();
            Assert.Contains(props, p => p.PropertyName.Equals("autocenter", StringComparison.OrdinalIgnoreCase) && p.Value == "0");
        }
    }
}
