using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BIS.Core;
using BIS.P3D.ODOL;

namespace BIS.P3D.Conversion
{
    /// <summary>
    /// Writes ODOL embedded materials back to .rvmat text.
    /// Binarize copies each .rvmat into the ODOL; the source .rvmat is often not packed.
    /// </summary>
    public static class RvmatExtractor
    {
        private static readonly string[] PixelShaders =
        {
            "Normal", "NormalDXTA", "NormalMap", "NormalMapThrough", "NormalMapGrass", "NormalMapDiffuse",
            "Detail", "Interpolation", "Water", "WaterSimple", "White", "WhiteAlpha", "AlphaShadow",
            "AlphaNoShadow", "Dummy0", "DetailMacroAS", "NormalMapMacroAS", "NormalMapDiffuseMacroAS",
            "NormalMapSpecularMap", "NormalMapDetailSpecularMap", "NormalMapMacroASSpecularMap",
            "NormalMapDetailMacroASSpecularMap", "NormalMapSpecularDIMap", "NormalMapDetailSpecularDIMap",
            "NormalMapMacroASSpecularDIMap", "NormalMapDetailMacroASSpecularDIMap",
            "Terrain1", "Terrain2", "Terrain3", "Terrain4", "Terrain5", "Terrain6", "Terrain7", "Terrain8",
            "Terrain9", "Terrain10", "Terrain11", "Terrain12", "Terrain13", "Terrain14", "Terrain15",
            "TerrainSimple1", "TerrainSimple2", "TerrainSimple3", "TerrainSimple4", "TerrainSimple5",
            "TerrainSimple6", "TerrainSimple7", "TerrainSimple8", "TerrainSimple9", "TerrainSimple10",
            "TerrainSimple11", "TerrainSimple12", "TerrainSimple13", "TerrainSimple14", "TerrainSimple15",
            "Glass", "NonTL", "NormalMapSpecularThrough", "Grass", "NormalMapThroughSimple",
            "NormalMapSpecularThroughSimple", "Road", "Shore", "ShoreWet", "Road2Pass", "ShoreFoam",
            "NonTLFlare", "NormalMapThroughLowEnd",
            "TerrainGrass1", "TerrainGrass2", "TerrainGrass3", "TerrainGrass4", "TerrainGrass5",
            "TerrainGrass6", "TerrainGrass7", "TerrainGrass8", "TerrainGrass9", "TerrainGrass10",
            "TerrainGrass11", "TerrainGrass12", "TerrainGrass13", "TerrainGrass14", "TerrainGrass15",
            "Crater1", "Crater2", "Crater3", "Crater4", "Crater5", "Crater6", "Crater7", "Crater8",
            "Crater9", "Crater10", "Crater11", "Crater12", "Crater13", "Crater14",
            "Sprite", "SpriteSimple", "Cloud", "Horizon", "Super", "Multi", "TerrainX", "TerrainSimpleX",
            "TerrainGrassX", "Tree", "TreePRT", "TreeSimple", "Skin", "CalmWater", "TreeAToC", "GrassAToC",
            "TreeAdv", "TreeAdvSimple", "TreeAdvTrunk", "TreeAdvTrunkSimple", "TreeAdvAToC",
            "TreeAdvSimpleAToC", "TreeSN", "SpriteExtTi", "TerrainSNX", "InterpolationAlpha", "VolCloud",
            "VolCloudSimple", "UnderwaterOcclusion", "SimulWeatherClouds", "SimulWeatherCloudsWithLightning",
            "SimulWeatherCloudsCPU", "SimulWeatherCloudsWithLightningCPU", "SuperExt", "SuperHair",
            "SuperHairAtoC", "Caustics", "Refract", "SpriteRefract", "SpriteRefractSimple", "SuperAToC",
            "NonTLFlareNew", "NonTLFlareLight", "TerrainNoDetailX", "TerrainNoDetailSNX", "TerrainSimpleSNX",
            "NormalPiP", "NonTLFlareNewNoOcclusion", "Empty", "Point", "TreeAdvTrans", "TreeAdvTransAToC",
            "Collimator", "LODDiag", "DepthOnly",
        };

        private static readonly string[] VertexShaders =
        {
            "Basic", "NormalMap", "NormalMapDiffuse", "Grass", "Dummy2", "Dummy3", "ShadowVolume", "Water",
            "WaterSimple", "Sprite", "Point", "NormalMapThrough", "Dummy3", "Terrain", "BasicAS",
            "NormalMapAS", "NormalMapDiffuseAS", "Glass", "NormalMapSpecularThrough",
            "NormalMapThroughNoFade", "NormalMapSpecularThroughNoFade", "Shore", "TerrainGrass", "Super",
            "Multi", "Tree", "TreeNoFade", "TreePRT", "TreePRTNoFade", "Skin", "CalmWater", "TreeAdv",
            "TreeAdvTrunk", "VolCloud", "Road", "UnderwaterOcclusion", "SimulWeatherClouds",
            "SimulWeatherCloudsCPU", "SpriteOnSurface", "TreeAdvModNormals", "Refract",
            "SimulWeatherCloudsGS", "BasicFade", "Star", "TreeAdvNoFade",
        };

        private static readonly string[] UvSources =
        {
            "none", "tex", "texWaterAnim", "pos", "norm", "tex1", "worldPos", "worldNorm", "texShoreAnim",
        };

        private static readonly string[] TextureFilters = { "Point", "Linear", "Trilinear", "Anizotropic" };

        private static readonly string[] MainLights =
        {
            "None", "Sun", "Sky", "Horizon", "Stars", "SunObject", "SunHaloObject", "MoonObject", "MoonHaloObject",
        };

        private static readonly string[] FogModes = { "None", "Fog", "Alpha", "FogAlpha", "FogSky" };

        private static readonly string[] RenderFlagNames =
        {
            "AlwaysInShadow", "NoZWrite", "LandShadow", "Dummy0", "NoColorWrite",
            "NoAlphaWrite", "AddBlend", "AlphaTest32", "AlphaTest64", "AlphaTest128",
            "AlphaInstancing", "NoTiWrite", "NoReceiveShadow", "NoLODBlend", "Special1",
        };

        /// <summary>
        /// Returns all distinct embedded materials of an ODOL model, keyed by material path.
        /// </summary>
        public static IReadOnlyDictionary<string, EmbeddedMaterial> CollectMaterials(BIS.P3D.ODOL.ODOL odol)
        {
            var result = new Dictionary<string, EmbeddedMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (var lod in odol?.Lods ?? Array.Empty<LOD>())
            {
                foreach (var mat in lod.Materials ?? Array.Empty<EmbeddedMaterial>())
                {
                    if (mat == null || string.IsNullOrWhiteSpace(mat.MaterialName)) continue;
                    // Procedural materials like "#(argb,...)" have no file.
                    if (mat.MaterialName.StartsWith("#", StringComparison.Ordinal)) continue;
                    if (!mat.MaterialName.EndsWith(".rvmat", StringComparison.OrdinalIgnoreCase)) continue;
                    result.TryAdd(mat.MaterialName, mat);
                }
            }
            return result;
        }

        /// <summary>Serializes one embedded material as .rvmat text.</summary>
        public static string Serialize(EmbeddedMaterial m)
        {
            if (m == null) throw new ArgumentNullException(nameof(m));
            var sb = new StringBuilder();
            sb.AppendLine("// Rebuilt from binarized P3D data by bis-tools.");
            sb.AppendLine($"ambient[] = {C(m.Ambient)};");
            sb.AppendLine($"diffuse[] = {C(m.Diffuse)};");
            sb.AppendLine($"forcedDiffuse[] = {C(m.ForcedDiffuse)};");
            sb.AppendLine($"emmisive[] = {C(m.Emissive)};");
            sb.AppendLine($"specular[] = {C(m.Specular)};");
            sb.AppendLine($"specularPower = {F(m.SpecularPower)};");
            sb.AppendLine($"PixelShaderID = {Q(Name(PixelShaders, m.PixelShader))};");
            sb.AppendLine($"VertexShaderID = {Q(Name(VertexShaders, m.VertexShader))};");
            if (m.MainLight != 1 && m.MainLight < MainLights.Length)
                sb.AppendLine($"mainLight = {Q(MainLights[m.MainLight])};");
            if (m.FogMode != 1 && m.FogMode < FogModes.Length)
                sb.AppendLine($"fogMode = {Q(FogModes[m.FogMode])};");
            if (!string.IsNullOrEmpty(m.SurfaceFile))
                sb.AppendLine($"surfaceInfo = {Q(m.SurfaceFile)};");
            if (m.RenderFlags != 0)
            {
                var flags = new List<string>();
                uint remaining = m.RenderFlags;
                for (int bit = 0; bit < RenderFlagNames.Length; bit++)
                {
                    uint mask = 1u << bit;
                    if ((remaining & mask) != 0)
                    {
                        flags.Add(Q(RenderFlagNames[bit]));
                        remaining &= ~mask;
                    }
                }
                if (flags.Count > 0)
                    sb.AppendLine($"renderFlags[] = {{{string.Join(", ", flags)}}};");
                if (remaining != 0)
                    sb.AppendLine($"// unknown renderFlags bits: 0x{remaining:X}");
            }

            var textures = m.StageTextures ?? Array.Empty<StageTexture>();
            var transforms = m.StageTransforms ?? Array.Empty<StageTransform>();

            // Stage 0 is the face texture; the .rvmat starts at Stage1.
            for (int i = 1; i < textures.Length; i++)
            {
                var tex = textures[i];
                int tIdx = m.Version >= 8 ? (int)tex.StageID : i;
                var tr = tIdx >= 0 && tIdx < transforms.Length ? transforms[tIdx] : null;
                AppendStage(sb, "Stage" + i, tex, tr);
            }

            if (m.StageTI != null && !string.IsNullOrEmpty(m.StageTI.Texture))
                AppendStage(sb, "StageTI", m.StageTI, null);

            return sb.ToString();
        }

        private static void AppendStage(StringBuilder sb, string name, StageTexture tex, StageTransform? tr)
        {
            sb.AppendLine($"class {name}");
            sb.AppendLine("{");
            sb.AppendLine($"\ttexture = {Q(tex.Texture)};");
            if (tex.TextureFilter != 3 && tex.TextureFilter < TextureFilters.Length)
                sb.AppendLine($"\tfilter = {Q(TextureFilters[tex.TextureFilter])};");
            if (tex.UseWorldEnvMap)
                sb.AppendLine("\tuseWorldEnvMap = 1;");
            if (tr != null)
            {
                var src = tr.UvSource < UvSources.Length ? UvSources[tr.UvSource] : "tex";
                sb.AppendLine($"\tuvSource = {Q(src)};");
                var x = tr.Transformation.Matrix;
                sb.AppendLine("\tclass uvTransform");
                sb.AppendLine("\t{");
                sb.AppendLine($"\t\taside[] = {{{F(x.M11)}, {F(x.M12)}, {F(x.M13)}}};");
                sb.AppendLine($"\t\tup[] = {{{F(x.M21)}, {F(x.M22)}, {F(x.M23)}}};");
                sb.AppendLine($"\t\tdir[] = {{{F(x.M31)}, {F(x.M32)}, {F(x.M33)}}};");
                sb.AppendLine($"\t\tpos[] = {{{F(x.M41)}, {F(x.M42)}, {F(x.M43)}}};");
                sb.AppendLine("\t};");
            }
            sb.AppendLine("};");
        }

        private static string Name(string[] table, uint id) =>
            id < table.Length ? table[id] : id.ToString(CultureInfo.InvariantCulture);

        private static string Q(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        private static string F(float f) => f.ToString("0.######", CultureInfo.InvariantCulture);

        private static string C(ColorP c) => $"{{{F(c.Red)}, {F(c.Green)}, {F(c.Blue)}, {F(c.Alpha)}}}";
    }
}
