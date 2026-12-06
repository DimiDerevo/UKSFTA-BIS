using System;
using System.Collections.Generic;
using System.Linq;
using BIS.Core.Config;
using BIS.Core.Math;

namespace BIS.RTM.Conversion
{
    public sealed class SkeletonDefinition
    {
        public string Name { get; }
        public IReadOnlyList<(string Bone, string Parent)> Bones { get; }
        public IReadOnlyDictionary<string, Vector3P>? Pivots { get; }
        public string? WeaponBone { get; }

        public SkeletonDefinition(
            string name,
            IReadOnlyList<(string Bone, string Parent)> bones,
            IReadOnlyDictionary<string, Vector3P>? pivots = null,
            string? weaponBone = null)
        {
            Name = name;
            Bones = bones;
            Pivots = pivots;
            WeaponBone = weaponBone;
        }

        public SkeletonDefinition WithPivots(IReadOnlyDictionary<string, Vector3P> pivots, string? weaponBone = null) =>
            new(Name, Bones, pivots, weaponBone ?? WeaponBone);

        public static List<SkeletonDefinition> ParseModelCfg(string configText)
        {
            var result = new List<SkeletonDefinition>();
            if (string.IsNullOrWhiteSpace(configText)) return result;

            var tokens = ConfigTokenizer.Tokenize(configText, "model.cfg")
                .Where(t => t.Type != ConfigTokenType.Newline);
            var parsed = new ConfigParser().Parse(tokens);
            var cfgSkeletons = parsed.Root?.GetClass("CfgSkeletons");
            if (cfgSkeletons == null) return result;

            var byName = new Dictionary<string, ParamClass>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in cfgSkeletons.Entries.OfType<ParamClass>())
                byName[entry.Name] = entry;

            foreach (var cls in cfgSkeletons.Entries.OfType<ParamClass>())
            {
                if (cls.Name.Equals("Default", StringComparison.OrdinalIgnoreCase)) continue;
                var bones = ResolveBones(cls, byName, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                if (bones.Count > 0)
                    result.Add(new SkeletonDefinition(cls.Name, bones));
            }
            return result;
        }

        private static List<(string Bone, string Parent)> ResolveBones(
            ParamClass cls,
            Dictionary<string, ParamClass> byName,
            HashSet<string> visited)
        {
            var bones = new List<(string Bone, string Parent)>();
            if (!visited.Add(cls.Name)) return bones;

            var inherit = cls.GetValue<string>("skeletonInherit", "");
            if (!string.IsNullOrWhiteSpace(inherit) && byName.TryGetValue(inherit, out var parentCls))
                bones.AddRange(ResolveBones(parentCls, byName, visited));
            else if (!string.IsNullOrWhiteSpace(cls.BaseClassName) && byName.TryGetValue(cls.BaseClassName, out var baseCls))
                bones.AddRange(ResolveBones(baseCls, byName, visited));

            var arr = cls.GetArray<string>("skeletonBones");
            if (arr != null)
            {
                for (int i = 0; i + 1 < arr.Length; i += 2)
                {
                    string bone = arr[i] ?? "";
                    string parent = arr[i + 1] ?? "";
                    if (!string.IsNullOrEmpty(bone))
                        bones.Add((bone, parent));
                }
            }
            return bones;
        }

        public static SkeletonDefinition? SelectBest(
            IEnumerable<string> rtmBones,
            IEnumerable<SkeletonDefinition>? candidates)
        {
            var boneSet = new HashSet<string>(rtmBones ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            if (boneSet.Count == 0) return null;

            SkeletonDefinition? best = null;
            int bestMatches = 0;

            if (candidates != null)
            {
                foreach (var c in candidates)
                {
                    int matches = c.Bones.Count(b => boneSet.Contains(b.Bone));
                    if (matches > bestMatches)
                    {
                        bestMatches = matches;
                        best = c;
                    }
                }
            }

            int manMatches = BuiltInSkeletons.Ofp2ManSkeleton.Bones.Count(b => boneSet.Contains(b.Bone));
            if (manMatches > bestMatches && manMatches >= 3 && manMatches * 5 >= boneSet.Count * 2)
                return BuiltInSkeletons.Ofp2ManSkeleton;

            return bestMatches >= 2 ? best : null;
        }
    }

    public static class BuiltInSkeletons
    {
        private static readonly (string Bone, string Parent)[] ManBones =
        {
            ("pelvis", ""),
            ("spine", "pelvis"),
            ("spine1", "spine"),
            ("spine2", "spine1"),
            ("spine3", "spine2"),
            ("neck", "spine3"),
            ("neck1", "neck"),
            ("head", "neck1"),
            ("face_hub", "head"),
            ("face_jawbone", "face_hub"),
            ("face_jowl", "face_jawbone"),
            ("face_chopright", "face_jawbone"),
            ("face_chopleft", "face_jawbone"),
            ("face_liplowermiddle", "face_jawbone"),
            ("face_liplowerleft", "face_jawbone"),
            ("face_liplowerright", "face_jawbone"),
            ("face_chin", "face_jawbone"),
            ("face_tongue", "face_jawbone"),
            ("face_cornerright", "face_hub"),
            ("face_cheeksideright", "face_cornerright"),
            ("face_cornerleft", "face_hub"),
            ("face_cheeksideleft", "face_cornerleft"),
            ("face_cheekfrontright", "face_hub"),
            ("face_cheekfrontleft", "face_hub"),
            ("face_cheekupperright", "face_hub"),
            ("face_cheekupperleft", "face_hub"),
            ("face_lipuppermiddle", "face_hub"),
            ("face_lipupperright", "face_hub"),
            ("face_lipupperleft", "face_hub"),
            ("face_nostrilright", "face_hub"),
            ("face_nostrilleft", "face_hub"),
            ("face_forehead", "face_hub"),
            ("face_browfrontright", "face_forehead"),
            ("face_browfrontleft", "face_forehead"),
            ("face_browmiddle", "face_forehead"),
            ("face_browsideright", "face_forehead"),
            ("face_browsideleft", "face_forehead"),
            ("face_eyelids", "face_hub"),
            ("face_eyelidupperright", "face_hub"),
            ("face_eyelidupperleft", "face_hub"),
            ("face_eyelidlowerright", "face_hub"),
            ("face_eyelidlowerleft", "face_hub"),
            ("eyeleft", "face_hub"),
            ("eyeright", "face_hub"),
            ("leftshoulder", "spine3"),
            ("leftarm", "leftshoulder"),
            ("leftarmroll", "leftarm"),
            ("leftforearm", "leftarmroll"),
            ("leftforearmroll", "leftforearm"),
            ("lefthand", "leftforearmroll"),
            ("lefthandring", "lefthand"),
            ("lefthandring1", "lefthandring"),
            ("lefthandring2", "lefthandring1"),
            ("lefthandring3", "lefthandring2"),
            ("lefthandpinky1", "lefthandring"),
            ("lefthandpinky2", "lefthandpinky1"),
            ("lefthandpinky3", "lefthandpinky2"),
            ("lefthandmiddle1", "lefthand"),
            ("lefthandmiddle2", "lefthandmiddle1"),
            ("lefthandmiddle3", "lefthandmiddle2"),
            ("lefthandindex1", "lefthand"),
            ("lefthandindex2", "lefthandindex1"),
            ("lefthandindex3", "lefthandindex2"),
            ("lefthandthumb1", "lefthand"),
            ("lefthandthumb2", "lefthandthumb1"),
            ("lefthandthumb3", "lefthandthumb2"),
            ("rightshoulder", "spine3"),
            ("rightarm", "rightshoulder"),
            ("rightarmroll", "rightarm"),
            ("rightforearm", "rightarmroll"),
            ("rightforearmroll", "rightforearm"),
            ("righthand", "rightforearmroll"),
            ("righthandring", "righthand"),
            ("righthandring1", "righthandring"),
            ("righthandring2", "righthandring1"),
            ("righthandring3", "righthandring2"),
            ("righthandpinky1", "righthandring"),
            ("righthandpinky2", "righthandpinky1"),
            ("righthandpinky3", "righthandpinky2"),
            ("righthandmiddle1", "righthand"),
            ("righthandmiddle2", "righthandmiddle1"),
            ("righthandmiddle3", "righthandmiddle2"),
            ("righthandindex1", "righthand"),
            ("righthandindex2", "righthandindex1"),
            ("righthandindex3", "righthandindex2"),
            ("righthandthumb1", "righthand"),
            ("righthandthumb2", "righthandthumb1"),
            ("righthandthumb3", "righthandthumb2"),
            ("weapon", "spine1"),
            ("launcher", "spine1"),
            ("camera", "pelvis"),
            ("leftupleg", "pelvis"),
            ("leftuplegroll", "leftupleg"),
            ("leftleg", "leftuplegroll"),
            ("leftlegroll", "leftleg"),
            ("leftfoot", "leftlegroll"),
            ("lefttoebase", "leftfoot"),
            ("rightupleg", "pelvis"),
            ("rightuplegroll", "rightupleg"),
            ("rightleg", "rightuplegroll"),
            ("rightlegroll", "rightleg"),
            ("rightfoot", "rightlegroll"),
            ("righttoebase", "rightfoot"),
        };

        private static readonly Dictionary<string, Vector3P> ManPivots =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["pelvis"] = new(0.000000f, 0.000000f, 0.000000f),
                ["spine"] = new(0.000000f, 0.000000f, 0.000000f),
                ["spine1"] = new(0.002484f, 0.155811f, 0.012290f),
                ["spine2"] = new(0.000001f, 0.286496f, 0.026559f),
                ["spine3"] = new(0.000001f, 0.438151f, 0.033227f),
                ["neck"] = new(0.000004f, 0.555096f, 0.024622f),
                ["neck1"] = new(0.000006f, 0.626376f, 0.007958f),
                ["head"] = new(0.000006f, 0.667501f, 0.006139f),
                ["leftshoulder"] = new(0.063942f, 0.499890f, 0.004582f),
                ["leftarm"] = new(0.202950f, 0.476678f, 0.049960f),
                ["leftarmroll"] = new(0.281605f, 0.389846f, 0.058874f),
                ["leftforearm"] = new(0.377977f, 0.283454f, 0.069797f),
                ["leftforearmroll"] = new(0.474781f, 0.179518f, 0.070979f),
                ["lefthand"] = new(0.586509f, 0.065991f, 0.074201f),
                ["lefthandindex1"] = new(0.650706f, 0.004597f, 0.037788f),
                ["lefthandindex2"] = new(0.678606f, -0.022313f, 0.027988f),
                ["lefthandindex3"] = new(0.695292f, -0.038411f, 0.022127f),
                ["lefthandmiddle1"] = new(0.655245f, 0.000539f, 0.060935f),
                ["lefthandmiddle2"] = new(0.685138f, -0.030875f, 0.059091f),
                ["lefthandmiddle3"] = new(0.703016f, -0.049665f, 0.057986f),
                ["lefthandring"] = new(0.633153f, 0.018783f, 0.078572f),
                ["lefthandpinky1"] = new(0.640941f, 0.004039f, 0.105536f),
                ["lefthandpinky2"] = new(0.659788f, -0.013454f, 0.111857f),
                ["lefthandpinky3"] = new(0.674597f, -0.027198f, 0.116823f),
                ["lefthandring1"] = new(0.650866f, 0.001497f, 0.082159f),
                ["lefthandring2"] = new(0.675718f, -0.022794f, 0.089724f),
                ["lefthandring3"] = new(0.692768f, -0.039459f, 0.094914f),
                ["lefthandthumb1"] = new(0.589669f, 0.062433f, 0.047101f),
                ["lefthandthumb2"] = new(0.612880f, 0.036613f, 0.008124f),
                ["lefthandthumb3"] = new(0.631536f, 0.013661f, -0.009552f),
                ["rightshoulder"] = new(-0.063939f, 0.499891f, 0.004582f),
                ["rightarm"] = new(-0.202949f, 0.476685f, 0.049960f),
                ["rightarmroll"] = new(-0.281607f, 0.389853f, 0.058847f),
                ["rightforearm"] = new(-0.377984f, 0.283462f, 0.069736f),
                ["rightforearmroll"] = new(-0.474782f, 0.179521f, 0.070946f),
                ["righthand"] = new(-0.586504f, 0.065988f, 0.074200f),
                ["righthandindex1"] = new(-0.650701f, 0.004594f, 0.037788f),
                ["righthandindex2"] = new(-0.678599f, -0.022319f, 0.027988f),
                ["righthandindex3"] = new(-0.695284f, -0.038417f, 0.022127f),
                ["righthandmiddle1"] = new(-0.655232f, 0.000527f, 0.060935f),
                ["righthandmiddle2"] = new(-0.685119f, -0.030892f, 0.059090f),
                ["righthandmiddle3"] = new(-0.702994f, -0.049684f, 0.057985f),
                ["righthandring"] = new(-0.633138f, 0.018770f, 0.078571f),
                ["righthandpinky1"] = new(-0.640915f, 0.004014f, 0.105531f),
                ["righthandpinky2"] = new(-0.659757f, -0.013484f, 0.111851f),
                ["righthandpinky3"] = new(-0.674562f, -0.027233f, 0.116816f),
                ["righthandring1"] = new(-0.650847f, 0.001479f, 0.082157f),
                ["righthandring2"] = new(-0.675693f, -0.022819f, 0.089719f),
                ["righthandring3"] = new(-0.692738f, -0.039488f, 0.094908f),
                ["righthandthumb1"] = new(-0.589672f, 0.062439f, 0.047100f),
                ["righthandthumb2"] = new(-0.612891f, 0.036627f, 0.008122f),
                ["righthandthumb3"] = new(-0.631548f, 0.013677f, -0.009556f),
                ["leftupleg"] = new(0.114383f, -0.059538f, -0.000061f),
                ["leftuplegroll"] = new(0.127290f, -0.263387f, -0.009395f),
                ["leftleg"] = new(0.140197f, -0.467244f, -0.018729f),
                ["leftlegroll"] = new(0.153857f, -0.661953f, 0.028354f),
                ["leftfoot"] = new(0.169521f, -0.889396f, 0.082909f),
                ["lefttoebase"] = new(0.173758f, -0.996959f, -0.030199f),
                ["rightupleg"] = new(-0.114384f, -0.059538f, -0.000061f),
                ["rightuplegroll"] = new(-0.127290f, -0.263388f, -0.009395f),
                ["rightleg"] = new(-0.140198f, -0.467244f, -0.018729f),
                ["rightlegroll"] = new(-0.153857f, -0.661953f, 0.028354f),
                ["rightfoot"] = new(-0.169521f, -0.889395f, 0.082909f),
                ["righttoebase"] = new(-0.173758f, -0.996959f, -0.030199f),
            };

        public static readonly SkeletonDefinition Ofp2ManSkeleton =
            new("OFP2_ManSkeleton", ManBones, ManPivots, weaponBone: "weapon");
    }
}
