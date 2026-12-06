using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BIS.Core.Math;
using BIS.P3D.ODOL;

namespace BIS.P3D.Conversion
{
    /// <summary>
    /// Rebuilds model.cfg data (CfgSkeletons + CfgModels) from binarized ODOL models.
    /// Binarization bakes model.cfg into the P3D; ODOL to MLOD conversion loses it.
    /// Add one or more models, then call <see cref="ToConfigText"/> to get one
    /// merged model.cfg for a directory.
    /// </summary>
    public sealed class ModelCfgBuilder
    {
        private const float MemoryLodResolution = 1e15f;

        private static readonly string[] AnimTypeNames =
        {
            "rotation", "rotationX", "rotationY", "rotationZ",
            "translation", "translationX", "translationY", "translationZ",
            "direct", "hide",
        };

        private static readonly string[] SourceAddressNames = { "clamp", "mirror", "loop" };

        private readonly List<SkeletonEntry> skeletons = new();
        private readonly List<ModelEntry> models = new();

        /// <summary>Number of CfgModels entries added so far.</summary>
        public int ModelCount => models.Count;

        /// <summary>True when nothing useful was added.</summary>
        public bool IsEmpty => skeletons.Count == 0 && models.Count == 0;

        /// <summary>
        /// Arma looks up CfgModels by the P3D base name, with any of the chars
        /// <c>" -/()"</c> replaced by '_'.
        /// </summary>
        public static string GetModelClassName(string p3dPath)
        {
            var name = Path.GetFileNameWithoutExtension(p3dPath.Replace('\\', '/'));
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
                sb.Append(" -/()".IndexOf(c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        /// <summary>
        /// Adds the skeleton and CfgModels entry of one ODOL model.
        /// Returns false if the model has no skeleton, sections or animations.
        /// </summary>
        public bool Add(string p3dPath, BIS.P3D.ODOL.ODOL odol)
        {
            if (odol == null) throw new ArgumentNullException(nameof(odol));

            var skeleton = odol.ModelInfo?.Skeleton;
            string skeletonName = skeleton?.SkeletonName ?? "";
            var bones = skeleton?.SkeletonBoneNames ?? Array.Empty<SkeletonBoneName>();

            var sections = CollectSections(odol);
            var anims = CollectAnimations(odol, bones, out _);
            var thermal = odol.ModelInfo != null
                ? new ThermalSettings(odol.ModelInfo.HtMin, odol.ModelInfo.HtMax, odol.ModelInfo.AfMax,
                    odol.ModelInfo.MfMax, odol.ModelInfo.MFact, odol.ModelInfo.TBody)
                : null;
            bool hasThermal = thermal != null && thermal.HasAny;

            if (string.IsNullOrEmpty(skeletonName) && sections.Count == 0 && anims.Count == 0 && !hasThermal)
                return false;

            if (!string.IsNullOrEmpty(skeletonName)
                && !skeletons.Any(s => s.Name.Equals(skeletonName, StringComparison.OrdinalIgnoreCase)))
            {
                skeletons.Add(new SkeletonEntry(skeletonName, skeleton!.IsDiscrete, skeleton.PivotsNameObsolete ?? "", bones));
            }

            var className = GetModelClassName(p3dPath);
            models.RemoveAll(m => m.ClassName.Equals(className, StringComparison.OrdinalIgnoreCase));
            models.Add(new ModelEntry(className, skeletonName, sections, anims, thermal));
            return true;
        }

        /// <summary>Serializes everything added so far as model.cfg text.</summary>
        public string ToConfigText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("// Rebuilt from binarized P3D data by bis-tools.");
            sb.AppendLine("// Base class inheritance is not stored in ODOL; all values are flattened.");
            sb.AppendLine();

            sb.AppendLine("class CfgSkeletons");
            sb.AppendLine("{");
            sb.AppendLine("\tclass Default");
            sb.AppendLine("\t{");
            sb.AppendLine("\t\tisDiscrete = 1;");
            sb.AppendLine("\t\tskeletonInherit = \"\";");
            sb.AppendLine("\t\tskeletonBones[] = {};");
            sb.AppendLine("\t};");
            foreach (var s in skeletons)
            {
                sb.AppendLine($"\tclass {s.Name}: Default");
                sb.AppendLine("\t{");
                sb.AppendLine($"\t\tisDiscrete = {(s.IsDiscrete ? 1 : 0)};");
                sb.AppendLine("\t\tskeletonInherit = \"\";");
                if (!string.IsNullOrEmpty(s.PivotsModel))
                    sb.AppendLine($"\t\tpivotsModel = {Q(s.PivotsModel)};");
                if (s.Bones.Count == 0)
                {
                    sb.AppendLine("\t\tskeletonBones[] = {};");
                }
                else
                {
                    sb.AppendLine("\t\tskeletonBones[] =");
                    sb.AppendLine("\t\t{");
                    for (int i = 0; i < s.Bones.Count; i++)
                    {
                        var b = s.Bones[i];
                        var sep = i < s.Bones.Count - 1 ? "," : "";
                        sb.AppendLine($"\t\t\t{Q(b.BoneName)}, {Q(b.ParentBoneName)}{sep}");
                    }
                    sb.AppendLine("\t\t};");
                }
                sb.AppendLine("\t};");
            }
            sb.AppendLine("};");
            sb.AppendLine();

            sb.AppendLine("class CfgModels");
            sb.AppendLine("{");
            sb.AppendLine("\tclass Default");
            sb.AppendLine("\t{");
            sb.AppendLine("\t\tsectionsInherit = \"\";");
            sb.AppendLine("\t\tsections[] = {};");
            sb.AppendLine("\t\tskeletonName = \"\";");
            sb.AppendLine("\t};");
            foreach (var m in models)
            {
                sb.AppendLine($"\tclass {m.ClassName}: Default");
                sb.AppendLine("\t{");
                sb.AppendLine($"\t\tskeletonName = {Q(m.SkeletonName)};");
                sb.AppendLine("\t\tsectionsInherit = \"\";");
                sb.AppendLine($"\t\tsections[] = {{{string.Join(", ", m.Sections.Select(Q))}}};");
                if (m.Thermal is { HasAny: true } th)
                {
                    sb.AppendLine($"\t\thtMin = {F(th.HtMin)};");
                    sb.AppendLine($"\t\thtMax = {F(th.HtMax)};");
                    sb.AppendLine($"\t\tafMax = {F(th.AfMax)};");
                    sb.AppendLine($"\t\tmfMax = {F(th.MfMax)};");
                    sb.AppendLine($"\t\tmFact = {F(th.MFact)};");
                    sb.AppendLine($"\t\ttBody = {F(th.TBody)};");
                }
                if (m.Animations.Count > 0)
                {
                    sb.AppendLine("\t\tclass Animations");
                    sb.AppendLine("\t\t{");
                    foreach (var a in m.Animations)
                    {
                        sb.AppendLine($"\t\t\tclass {a.ClassName}");
                        sb.AppendLine("\t\t\t{");
                        foreach (var line in a.Lines)
                            sb.AppendLine("\t\t\t\t" + line);
                        sb.AppendLine("\t\t\t};");
                    }
                    sb.AppendLine("\t\t};");
                }
                sb.AppendLine("\t};");
            }
            sb.AppendLine("};");
            return sb.ToString();
        }

        /// <summary>Convenience: model.cfg text for a single model, or null if it has no data.</summary>
        public static string? Extract(string p3dPath, BIS.P3D.ODOL.ODOL odol)
        {
            var b = new ModelCfgBuilder();
            return b.Add(p3dPath, odol) ? b.ToConfigText() : null;
        }

        private static List<string> CollectSections(BIS.P3D.ODOL.ODOL odol)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var lod in odol.Lods ?? Array.Empty<LOD>())
            {
                // Only visual resolution LODs carry model.cfg sections.
                if (lod.Resolution >= 1000f) continue;
                foreach (var sel in lod.NamedSelections ?? Array.Empty<NamedSelection>())
                {
                    if (sel == null || !sel.IsSectional || string.IsNullOrEmpty(sel.Name)) continue;
                    if (sel.Name.StartsWith("proxy:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(sel.Name)) result.Add(sel.Name);
                }
            }
            return result;
        }

        /// <summary>
        /// Returns 2-point axis selections that must be synthesized into the Memory LOD
        /// because they were not found among existing Memory LOD selections.
        /// </summary>
        internal static List<(string Name, Vector3P P0, Vector3P P1)> CollectSynthesizedAxes(BIS.P3D.ODOL.ODOL odol)
        {
            var bones = odol.ModelInfo?.Skeleton?.SkeletonBoneNames ?? Array.Empty<SkeletonBoneName>();
            CollectAnimations(odol, bones, out var synthesized);
            return synthesized;
        }

        private static List<AnimEntry> CollectAnimations(
            BIS.P3D.ODOL.ODOL odol,
            SkeletonBoneName[] bones,
            out List<(string Name, Vector3P P0, Vector3P P1)> synthesizedAxes)
        {
            var result = new List<AnimEntry>();
            synthesizedAxes = new List<(string Name, Vector3P P0, Vector3P P1)>();
            var animations = odol.Animations;
            if (animations?.AnimationClasses == null) return result;

            var memoryLod = odol.Lods?.FirstOrDefault(l => l.Resolution == MemoryLodResolution);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedMemSelections = new HashSet<string>(
                memoryLod?.NamedSelections?.Select(s => s?.Name).Where(n => !string.IsNullOrEmpty(n))!
                ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            for (int k = 0; k < animations.AnimationClasses.Length; k++)
            {
                var anim = animations.AnimationClasses[k];
                var lines = new List<string>();

                var className = MakeClassName(anim.AnimName, k);
                while (!usedNames.Add(className)) className += "_";

                string typeName = anim.AnimType < AnimTypeNames.Length ? AnimTypeNames[anim.AnimType] : "rotation";
                lines.Add($"type = {Q(typeName)};");
                lines.Add($"source = {Q(anim.AnimSource)};");

                // Selection = the bone this animation drives.
                int lodIdx = FindFirstLodWithBone(animations, k);
                string selection = "";
                if (lodIdx >= 0)
                {
                    int boneIdx = animations.Anims2Bones[lodIdx][k];
                    if (boneIdx >= 0 && boneIdx < bones.Length)
                        selection = bones[boneIdx].BoneName;
                }
                lines.Add($"selection = {Q(selection)};");

                if (anim.SourceAddress < SourceAddressNames.Length && anim.SourceAddress != 0)
                    lines.Add($"sourceAddress = {Q(SourceAddressNames[anim.SourceAddress])};");

                lines.Add($"minValue = {F(anim.MinValue)};");
                lines.Add($"maxValue = {F(anim.MaxValue)};");
                if (anim.MinPhase != anim.MinValue) lines.Add($"minPhase = {F(anim.MinPhase)};");
                if (anim.MaxPhase != anim.MaxValue) lines.Add($"maxPhase = {F(anim.MaxPhase)};");
                if (odol.Version >= 56)
                {
                    if (anim.AnimPeriod != 0f) lines.Add($"animPeriod = {F(anim.AnimPeriod)};");
                    if (anim.InitPhase != 0f) lines.Add($"initPhase = {F(anim.InitPhase)};");
                }

                switch (anim.AnimType)
                {
                    case 0:
                    case 1:
                    case 2:
                    case 3:
                        AddAxis(lines, animations, memoryLod, lodIdx, k, anim.AnimType, selection, className, synthesizedAxes, usedMemSelections);
                        lines.Add($"angle0 = {F(anim.Angle0)};");
                        lines.Add($"angle1 = {F(anim.Angle1)};");
                        break;
                    case 4:
                    case 5:
                    case 6:
                    case 7:
                        AddAxis(lines, animations, memoryLod, lodIdx, k, anim.AnimType, selection, className, synthesizedAxes, usedMemSelections);
                        lines.Add($"offset0 = {F(anim.Offset0)};");
                        lines.Add($"offset1 = {F(anim.Offset1)};");
                        break;
                    case 8:
                        lines.Add($"axisPos[] = {V(anim.AxisPos)};");
                        lines.Add($"axisDir[] = {V(anim.AxisDir)};");
                        lines.Add($"angle = {F(anim.Angle)};");
                        lines.Add($"axisOffset = {F(anim.AxisOffset)};");
                        break;
                    case 9:
                        lines.Add($"hideValue = {F(anim.HideValue)};");
                        if (odol.Version >= 55) lines.Add($"unHideValue = {F(anim.Unused55)};");
                        break;
                }

                result.Add(new AnimEntry(className, lines));
            }
            return result;
        }

        private static int FindFirstLodWithBone(Animations animations, int animIdx)
        {
            if (animations.Anims2Bones == null) return -1;
            for (int j = 0; j < animations.Anims2Bones.Length; j++)
            {
                var row = animations.Anims2Bones[j];
                if (row != null && animIdx < row.Length && row[animIdx] != -1) return j;
            }
            return -1;
        }

        /// <summary>
        /// ODOL stores only the resolved axis (position + direction). model.cfg needs
        /// a Memory LOD selection with two points. Find an existing 2-point selection
        /// that matches; else write the raw axis as a comment.
        /// </summary>
        private static void AddAxis(
            List<string> lines,
            Animations animations,
            LOD? memoryLod,
            int lodIdx,
            int animIdx,
            uint animType,
            string selection,
            string animClassName,
            List<(string Name, Vector3P P0, Vector3P P1)> synthesizedAxes,
            HashSet<string> usedMemSelections)
        {
            if (lodIdx < 0) return;
            var axis = animations.AxisData?[lodIdx]?[animIdx];
            if (axis == null || axis.Length < 2) return;

            var name = memoryLod != null ? FindAxisSelection(memoryLod, axis[0], axis[1], animType, selection) : null;
            if (name != null)
            {
                lines.Add($"axis = {Q(name)};");
                lines.Add("memory = 1;");
                return;
            }

            if (axis[1].Length > 1e-6f
                && (animType is 0 or 4 || (animType is 1 or 2 or 3 && axis[0].Length > 1e-4f)))
            {
                var p0 = axis[0];
                var p1 = new Vector3P(axis[0].Vector3 + axis[1].Vector3);
                string? existing = null;
                foreach (var s in synthesizedAxes)
                {
                    if (System.Numerics.Vector3.Distance(s.P0.Vector3, p0.Vector3) < 1e-4f
                        && System.Numerics.Vector3.Distance(s.P1.Vector3, p1.Vector3) < 1e-4f)
                    {
                        existing = s.Name;
                        break;
                    }
                }
                if (existing == null)
                {
                    existing = $"axis_{animClassName}";
                    while (!usedMemSelections.Add(existing)) existing += "_";
                    synthesizedAxes.Add((existing, p0, p1));
                }
                lines.Add($"axis = {Q(existing)};");
                lines.Add("memory = 1;");
            }
        }

        private static string? FindAxisSelection(LOD memoryLod, Vector3P pos, Vector3P dir, uint animType, string selection)
        {
            var verts = memoryLod.Vertices;
            if (verts == null) return null;

            const float tol = 0.002f;
            var candidates = new List<(string Name, int Score)>();
            foreach (var sel in memoryLod.NamedSelections ?? Array.Empty<NamedSelection>())
            {
                if (sel?.SelectedVertices == null || sel.SelectedVertices.Count != 2) continue;
                int i0 = sel.SelectedVertices[0], i1 = sel.SelectedVertices[1];
                if (i0 < 0 || i1 < 0 || i0 >= verts.Count || i1 >= verts.Count) continue;

                var a = verts[i0].Vector3;
                var b = verts[i1].Vector3;
                var seg = b - a;
                var d = dir.Vector3;
                if (seg.Length() < 1e-6f || d.Length() < 1e-6f) continue;

                if (animType == 4)
                {
                    // Translation stores the un-normalized stroke vector (b - a) in dir.
                    if (System.Numerics.Vector3.Distance(seg, d) >= tol) continue;
                }
                else
                {
                    var segDir = System.Numerics.Vector3.Normalize(seg);
                    var dDir = System.Numerics.Vector3.Normalize(d);
                    if (System.Numerics.Vector3.Dot(segDir, dDir) < 0.9995f) continue;
                    if (System.Numerics.Vector3.Cross(pos.Vector3 - a, segDir).Length() > tol) continue;
                }

                int score = 0;
                if (sel.Name.StartsWith("axis", StringComparison.OrdinalIgnoreCase)
                    || sel.Name.Contains("_axis", StringComparison.OrdinalIgnoreCase)) score += 2;
                if (!string.IsNullOrEmpty(selection)
                    && sel.Name.Contains(selection, StringComparison.OrdinalIgnoreCase)) score += 1;
                candidates.Add((sel.Name, score));
            }
            return candidates.OrderByDescending(c => c.Score).Select(c => c.Name).FirstOrDefault();
        }

        private static string MakeClassName(string animName, int index)
        {
            if (string.IsNullOrEmpty(animName)) return "Anim_" + index;
            var sb = new StringBuilder(animName.Length);
            foreach (var c in animName)
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            return sb.ToString();
        }

        private static string Q(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        private static string F(float f) => f.ToString("0.######", CultureInfo.InvariantCulture);

        private static string V(Vector3P v) => $"{{{F(v.X)}, {F(v.Y)}, {F(v.Z)}}}";

        private sealed record SkeletonEntry(string Name, bool IsDiscrete, string PivotsModel, IReadOnlyList<SkeletonBoneName> Bones);

        private sealed record ThermalSettings(float HtMin, float HtMax, float AfMax, float MfMax, float MFact, float TBody)
        {
            public bool HasAny => HtMin != 0f || HtMax != 0f || AfMax != 0f || MfMax != 0f || MFact != 0f || TBody != 0f;
        }

        private sealed record ModelEntry(string ClassName, string SkeletonName, List<string> Sections, List<AnimEntry> Animations, ThermalSettings? Thermal);

        private sealed record AnimEntry(string ClassName, List<string> Lines);
    }
}
