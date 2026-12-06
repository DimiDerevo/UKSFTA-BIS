using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using BIS.Core.Math;

namespace BIS.RTM.Conversion
{
    /// <summary>
    /// Converts binarized BMTR animations into unbinarized RTM (RTM_MDAT + RTM_0101)
    /// and generates companion .rtm.cfg sidecars for BMTR-only metadata.
    /// </summary>
    public static class RtmDebinarizer
    {
        public static RTM Convert(RTMB rtmb, SkeletonDefinition? skeleton = null)
        {
            if (rtmb == null) throw new ArgumentNullException(nameof(rtmb));

            skeleton ??= SkeletonDefinition.SelectBest(rtmb.BoneNames, null);

            var rtmBoneIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rtmb.BoneNames.Length; i++)
                rtmBoneIndex.TryAdd(rtmb.BoneNames[i], i);

            var parentByBone = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var orderedBones = new List<string>();
            if (skeleton != null)
            {
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (bone, parent) in skeleton.Bones)
                {
                    if (!string.IsNullOrEmpty(parent))
                        parentByBone[bone] = parent;
                    if (added.Add(bone))
                        orderedBones.Add(bone);
                }
            }

            // Ensure topological order (parent before child) if skeleton order was arbitrary.
            orderedBones = SortTopologically(orderedBones, parentByBone);

            int nPhases = rtmb.Phases.Length;
            int nBones = rtmb.BoneNames.Length;
            var transforms = new Matrix4P[nPhases, nBones];
            var worldByBone = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);

            for (int f = 0; f < nPhases; f++)
            {
                worldByBone.Clear();
                var phase = rtmb.Phases[f];

                foreach (var bone in orderedBones)
                {
                    Matrix4x4 local = Matrix4x4.Identity;
                    if (rtmBoneIndex.TryGetValue(bone, out int bIdx) && bIdx < phase.Length)
                    {
                        local = phase[bIdx].ToLocalMatrix().Matrix;
                    }

                    if (parentByBone.TryGetValue(bone, out var parent) && worldByBone.TryGetValue(parent, out var mParent))
                        worldByBone[bone] = local * mParent;
                    else
                        worldByBone[bone] = local;
                }

                for (int b = 0; b < nBones; b++)
                {
                    string bone = rtmb.BoneNames[b];
                    Matrix4x4 m = worldByBone.TryGetValue(bone, out var wm)
                        ? wm
                        : (b < phase.Length ? phase[b].ToLocalMatrix().Matrix : Matrix4x4.Identity);

                    if (rtmb.Reversed)
                    {
                        m.M12 = -m.M12;
                        m.M21 = -m.M21;
                        m.M23 = -m.M23;
                        m.M32 = -m.M32;
                        m.M41 = -m.M41;
                        m.M43 = -m.M43;
                    }

                    transforms[f, b] = new Matrix4P(m);
                }
            }

            var metaData = new List<KeyValuePair<string, string>>();
            if (rtmb.MetaDataValues != null)
            {
                if (rtmb.MetaDataValues.Length > 0 && !string.IsNullOrEmpty(rtmb.MetaDataValues[0]))
                    metaData.Add(new KeyValuePair<string, string>("walkcycles", rtmb.MetaDataValues[0]));
                if (rtmb.MetaDataValues.Length > 1 && !string.IsNullOrEmpty(rtmb.MetaDataValues[1]))
                    metaData.Add(new KeyValuePair<string, string>("animlength", rtmb.MetaDataValues[1]));
            }

            var keystones = new List<(float Time, string Name, string Value)>();
            if (rtmb.AnimKeyStones != null)
            {
                foreach (var ks in rtmb.AnimKeyStones)
                {
                    if (ks == null) continue;
                    string ksName = !string.IsNullOrEmpty(ks.StringID) ? ks.StringID : "stepSound";
                    keystones.Add((ks.Time, ksName, ks.Value ?? string.Empty));
                }
            }

            var disp = rtmb.Reversed
                ? new Vector3P(-rtmb.Step.X, rtmb.Step.Y, -rtmb.Step.Z)
                : rtmb.Step;

            return new RTM(disp, rtmb.BoneNames, rtmb.PhaseTimes, transforms, metaData, keystones);
        }

        public static string SerializeSidecar(RTMB rtmb, string? skeletonName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// Rebuilt from binarized BMTR animation by bis-tools.");
            sb.AppendLine("class RtmMeta");
            sb.AppendLine("{");
            sb.AppendLine($"\tversion = {rtmb.Version};");
            sb.AppendLine($"\treversed = {(rtmb.Reversed ? 1 : 0)};");
            sb.AppendLine($"\tpreloadCount = {rtmb.PreloadCount};");
            if (!string.IsNullOrEmpty(skeletonName))
                sb.AppendLine($"\tskeleton = {Q(skeletonName)};");
            sb.AppendLine($"\tstep[] = {{{F(rtmb.Step.X)}, {F(rtmb.Step.Y)}, {F(rtmb.Step.Z)}}};");

            if (rtmb.MetaDataValues != null)
            {
                if (rtmb.MetaDataValues.Length > 0 && !string.IsNullOrEmpty(rtmb.MetaDataValues[0]))
                    sb.AppendLine($"\twalkCycles = {Q(rtmb.MetaDataValues[0])};");
                if (rtmb.MetaDataValues.Length > 1 && !string.IsNullOrEmpty(rtmb.MetaDataValues[1]))
                    sb.AppendLine($"\tanimLength = {Q(rtmb.MetaDataValues[1])};");
            }

            if (rtmb.AnimKeyStones != null && rtmb.AnimKeyStones.Length > 0)
            {
                sb.AppendLine("\tclass Keystones");
                sb.AppendLine("\t{");
                for (int i = 0; i < rtmb.AnimKeyStones.Length; i++)
                {
                    var ks = rtmb.AnimKeyStones[i];
                    string ksName = !string.IsNullOrEmpty(ks.StringID) ? ks.StringID : "stepSound";
                    sb.AppendLine($"\t\tclass Key_{i}");
                    sb.AppendLine("\t\t{");
                    sb.AppendLine($"\t\t\ttime = {F(ks.Time)};");
                    sb.AppendLine($"\t\t\tname = {Q(ksName)};");
                    sb.AppendLine($"\t\t\tvalue = {Q(ks.Value)};");
                    sb.AppendLine("\t\t};");
                }
                sb.AppendLine("\t};");
            }

            sb.AppendLine("};");
            return sb.ToString();
        }

        private static List<string> SortTopologically(
            List<string> bones,
            Dictionary<string, string> parentByBone)
        {
            var result = new List<string>(bones.Count);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Visit(string b)
            {
                if (visited.Contains(b) || !visiting.Add(b)) return;
                if (parentByBone.TryGetValue(b, out var p) && !string.IsNullOrEmpty(p))
                    Visit(p);
                visiting.Remove(b);
                if (visited.Add(b))
                    result.Add(b);
            }

            foreach (var b in bones)
                Visit(b);

            return result;
        }

        private static string Q(string? s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        private static string F(float f) => f.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
