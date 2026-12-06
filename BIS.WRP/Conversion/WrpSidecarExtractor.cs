using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BIS.WRP.Conversion
{
    /// <summary>
    /// Serializes OPRW-only metadata (peaks, static entities, roadnet, material flags)
    /// that is not represented in editable 8WVR format into a companion .wrp.cfg file.
    /// </summary>
    public static class WrpSidecarExtractor
    {
        public static string SerializeSidecar(OPRW wrp)
        {
            if (wrp == null) throw new ArgumentNullException(nameof(wrp));

            var sb = new StringBuilder();
            sb.AppendLine("// Rebuilt from binarized OPRW terrain by bis-tools.");
            sb.AppendLine("class WrpMeta");
            sb.AppendLine("{");
            sb.AppendLine($"\tversion = {wrp.Version};");
            sb.AppendLine($"\tappId = {wrp.AppID};");
            sb.AppendLine($"\tlandRange[] = {{ {wrp.LandRangeX}, {wrp.LandRangeY} }};");
            sb.AppendLine($"\tterrainRange[] = {{ {wrp.TerrainRangeX}, {wrp.TerrainRangeY} }};");
            sb.AppendLine($"\tcellSize = {F(wrp.CellSize)};");
            sb.AppendLine($"\tmaxObjectId = {wrp.MaxObjectId};");
            sb.AppendLine($"\tobjectsCount = {wrp.Objects?.Length ?? 0};");
            sb.AppendLine($"\tmodelsCount = {wrp.Models?.Length ?? 0};");

            if (wrp.MatFlags != null && wrp.MatFlags.Length > 0)
            {
                sb.Append("\tmaterialFlags[] = { ");
                sb.Append(string.Join(", ", wrp.MatFlags.Select(b => b.ToString(CultureInfo.InvariantCulture))));
                sb.AppendLine(" };");
            }

            if (wrp.Mountains != null && wrp.Mountains.Length > 0)
            {
                sb.AppendLine("\tpeaks[] =");
                sb.AppendLine("\t{");
                for (int i = 0; i < wrp.Mountains.Length; i++)
                {
                    var p = wrp.Mountains[i];
                    var comma = i + 1 < wrp.Mountains.Length ? "," : "";
                    sb.AppendLine($"\t\t{{ {F(p.X)}, {F(p.Y)}, {F(p.Z)} }}{comma}");
                }
                sb.AppendLine("\t};");
            }

            if (wrp.EntityInfos != null && wrp.EntityInfos.Length > 0)
            {
                sb.AppendLine("\tclass Entities");
                sb.AppendLine("\t{");
                for (int i = 0; i < wrp.EntityInfos.Length; i++)
                {
                    var e = wrp.EntityInfos[i];
                    sb.AppendLine($"\t\tclass Entity_{i}");
                    sb.AppendLine("\t\t{");
                    sb.AppendLine($"\t\t\tclassName = {Q(e.ClassName)};");
                    sb.AppendLine($"\t\t\tshape = {Q(e.ShapeName)};");
                    sb.AppendLine($"\t\t\tobjectId = {(int)e.ObjectId};");
                    sb.AppendLine($"\t\t\tposition[] = {{ {F(e.Position.X)}, {F(e.Position.Y)}, {F(e.Position.Z)} }};");
                    sb.AppendLine("\t\t};");
                }
                sb.AppendLine("\t};");
            }

            if (wrp.Roadnet != null && wrp.Roadnet.Any(r => r != null && r.Length > 0))
            {
                sb.AppendLine("\tclass Roads");
                sb.AppendLine("\t{");
                for (int cellIdx = 0; cellIdx < wrp.Roadnet.Length; cellIdx++)
                {
                    var links = wrp.Roadnet[cellIdx];
                    if (links == null || links.Length == 0) continue;

                    sb.AppendLine($"\t\tclass Cell_{cellIdx}");
                    sb.AppendLine("\t\t{");
                    sb.AppendLine($"\t\t\tcellIndex = {cellIdx};");
                    for (int j = 0; j < links.Length; j++)
                    {
                        var link = links[j];
                        sb.AppendLine($"\t\t\tclass Link_{j}");
                        sb.AppendLine("\t\t\t{");
                        sb.AppendLine($"\t\t\t\tobjectId = {link.ObjectID};");
                        if (!string.IsNullOrEmpty(link.P3dPath))
                            sb.AppendLine($"\t\t\t\tp3d = {Q(link.P3dPath)};");
                        if (link.ConnectionTypes != null && link.ConnectionTypes.Length > 0)
                        {
                            sb.Append("\t\t\t\tconnectionTypes[] = { ");
                            sb.Append(string.Join(", ", link.ConnectionTypes.Select(t => t.ToString(CultureInfo.InvariantCulture))));
                            sb.AppendLine(" };");
                        }
                        if (link.Positions != null && link.Positions.Length > 0)
                        {
                            sb.Append("\t\t\t\tpositions[] = { ");
                            sb.Append(string.Join(", ", link.Positions.Select(p => $"{{ {F(p.X)}, {F(p.Y)}, {F(p.Z)} }}")));
                            sb.AppendLine(" };");
                        }
                        sb.AppendLine("\t\t\t};");
                    }
                    sb.AppendLine("\t\t};");
                }
                sb.AppendLine("\t};");
            }

            sb.AppendLine("};");
            return sb.ToString();
        }

        private static string Q(string? s) => "\"" + (s ?? string.Empty).Replace("\"", "\"\"") + "\"";

        private static string F(float f) => f.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
