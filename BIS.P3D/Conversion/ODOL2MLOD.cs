using System;
using System.Collections.Generic;
using System.Linq;
using BIS.Core;
using BIS.Core.Math;
using BIS.P3D.ODOL;
using BIS.P3D.MLOD;

namespace BIS.P3D.Conversion
{
    public static class ODOL2MLOD
    {
        /// <summary>ODOL version threshold for 32-bit (vs 16-bit) face indices.</summary>
        private const int LongFaceIndicesVersion = 69;

        private const float GeometryLodResolution = 1e13f;
        private const float MemoryLodResolution = 1e15f;

        public static BIS.P3D.MLOD.MLOD Convert(BIS.P3D.ODOL.ODOL odol)
        {
            var lods = new List<BIS.P3D.MLOD.P3DM_LOD>();
            var synthesizedAxes = ModelCfgBuilder.CollectSynthesizedAxes(odol);
            bool hasMemoryLod = false;

            foreach (var lod in odol.Lods)
            {
                try
                {
                    bool isMemory = System.Math.Abs(lod.Resolution - MemoryLodResolution) < 1e13f;
                    if (isMemory) hasMemoryLod = true;
                    lods.Add(ConvertLod(lod, odol.Version, odol.ModelInfo, isMemory ? synthesizedAxes : null));
                }
                catch (Exception ex)
                {
                    Terminal.Muted($"Failed converting LOD: {ex.Message}");
                    throw;
                }
            }

            if (!hasMemoryLod && synthesizedAxes.Count > 0)
                lods.Add(BuildSynthesizedMemoryLod(synthesizedAxes));

            return new BIS.P3D.MLOD.MLOD(lods.ToArray());
        }

        private static P3DM_LOD BuildSynthesizedMemoryLod(List<(string Name, Vector3P P0, Vector3P P1)> axes)
        {
            var points = new List<Point>(axes.Count * 2);
            foreach (var a in axes)
            {
                points.Add(new Point(a.P0, PointFlags.NONE));
                points.Add(new Point(a.P1, PointFlags.NONE));
            }
            var taggs = new List<Tagg>(axes.Count + 1);
            for (int i = 0; i < axes.Count; i++)
            {
                var pts = new byte[points.Count];
                pts[i * 2] = 1;
                pts[i * 2 + 1] = 1;
                taggs.Add(new NamedSelectionTagg(axes[i].Name, pts, Array.Empty<byte>()));
            }
            taggs.Add(new EOFTagg());
            return new P3DM_LOD(MemoryLodResolution, points.ToArray(), Array.Empty<Vector3P>(), Array.Empty<Face>(), taggs);
        }

        private static BIS.P3D.MLOD.P3DM_LOD ConvertLod(
            BIS.P3D.ODOL.LOD odolLod,
            int odolVersion,
            ModelInfo? modelInfo,
            List<(string Name, Vector3P P0, Vector3P P1)>? synthesizedAxes)
        {
            var vertices = odolLod.Vertices;
            int baseVertexCount = vertices.Count;

            // Map Normals (handle both normal and compressed)
            List<Vector3P> normalList;
            if (odolLod.Normals != null && odolLod.Normals.Count > 0)
            {
                normalList = odolLod.Normals.Select(n => n).ToList();
            }
            else if (odolLod.NormalsCompressed != null && odolLod.NormalsCompressed.Count > 0)
            {
                normalList = odolLod.NormalsCompressed.Select(n => (Vector3P)n).ToList();
            }
            else
            {
                normalList = new List<Vector3P>();
            }

            var pointList = new List<Point>(baseVertexCount + (odolLod.RawProxies?.Length ?? 0) * 3);
            for (int i = 0; i < baseVertexCount; i++)
            {
                pointList.Add(new Point(vertices[i], PointFlags.NONE));
            }

            var (baseFaces, odolFaceIndexMap) = ConvertFaces(odolLod, odolVersion, normalList.ToArray());
            var faceList = new List<Face>(baseFaces);

            // Reconstruct proxy triangles stripped from Polygons during binarization
            var reconstructedProxies = new List<(string SelName, int V0, int V1, int V2, int FaceIdx, int BoneIdx)>();
            if (odolLod.RawProxies != null && odolLod.RawProxies.Length > 0)
            {
                foreach (var prx in odolLod.RawProxies)
                {
                    if (prx == null) continue;
                    string selName = prx.NamedSelectionIndex >= 0
                        && odolLod.NamedSelections != null
                        && prx.NamedSelectionIndex < odolLod.NamedSelections.Length
                        ? odolLod.NamedSelections[prx.NamedSelectionIndex].Name
                        : $"proxy:{prx.ProxyModel}.{prx.SequenceID:D3}";

                    bool hasExistingFace = prx.NamedSelectionIndex >= 0
                        && odolLod.NamedSelections != null
                        && prx.NamedSelectionIndex < odolLod.NamedSelections.Length
                        && odolLod.NamedSelections[prx.NamedSelectionIndex].SelectedFaces?.Count > 0;
                    if (hasExistingFace) continue;

                    var m = prx.Transformation.Matrix;
                    var p0 = new Vector3P(m.M41, m.M42, m.M43);
                    var up = new System.Numerics.Vector3(m.M21, m.M22, m.M23);
                    up = up.LengthSquared() > 1e-12f ? System.Numerics.Vector3.Normalize(up) : System.Numerics.Vector3.UnitY;
                    var dir = new System.Numerics.Vector3(m.M31, m.M32, m.M33);
                    dir = dir.LengthSquared() > 1e-12f ? System.Numerics.Vector3.Normalize(dir) : System.Numerics.Vector3.UnitZ;

                    var p1 = new Vector3P(p0.Vector3 + up * 0.25f);
                    var p2 = new Vector3P(p0.Vector3 + dir * 0.5f);
                    var nrmVec = System.Numerics.Vector3.Cross(up, dir);
                    var nrm = nrmVec.LengthSquared() > 1e-12f
                        ? new Vector3P(System.Numerics.Vector3.Normalize(nrmVec))
                        : new Vector3P(0, 0, 1);

                    int v0 = pointList.Count;
                    pointList.Add(new Point(p0, PointFlags.NONE));
                    pointList.Add(new Point(p1, PointFlags.NONE));
                    pointList.Add(new Point(p2, PointFlags.NONE));

                    int nIdx = normalList.Count;
                    normalList.Add(nrm);

                    int fIdx = faceList.Count;
                    faceList.Add(new Face(3, new[]
                    {
                        new Vertex(v0, nIdx, 0, 0),
                        new Vertex(v0 + 1, nIdx, 0, 1),
                        new Vertex(v0 + 2, nIdx, 1, 0),
                        new Vertex(0, 0, 0, 0),
                    }, FaceFlags.DEFAULT, "", ""));

                    reconstructedProxies.Add((selName, v0, v0 + 1, v0 + 2, fIdx, prx.BoneIndex));
                }
            }

            // Append synthesized animation axis points to Memory LOD
            var addedAxes = new List<(string Name, int I0, int I1)>();
            if (synthesizedAxes != null && synthesizedAxes.Count > 0)
            {
                foreach (var ax in synthesizedAxes)
                {
                    int i0 = pointList.Count;
                    pointList.Add(new Point(ax.P0, PointFlags.NONE));
                    pointList.Add(new Point(ax.P1, PointFlags.NONE));
                    addedAxes.Add((ax.Name, i0, i0 + 1));
                }
            }

            var points = pointList.ToArray();
            var normals = normalList.ToArray();
            var faces = faceList.ToArray();

            var taggs = new List<Tagg>();

            // Map UV Sets
            if (odolLod.UvSets != null)
            {
                for (int i = 0; i < odolLod.UvSets.Length; i++)
                {
                    var uvs = odolLod.UvSets[i].GetUV();
                    var faceUVs = new float[faces.Length][,];
                    for (int f = 0; f < faces.Length; f++)
                    {
                        faceUVs[f] = new float[faces[f].VertexCount, 2];
                        for (int v = 0; v < faces[f].VertexCount; v++)
                        {
                            var vIdx = faces[f].Vertices[v].PointIndex;
                            if (uvs != null && vIdx < uvs.Length)
                            {
                                faceUVs[f][v, 0] = uvs[vIdx].X;
                                faceUVs[f][v, 1] = uvs[vIdx].Y;
                            }
                        }
                    }
                    taggs.Add(new UVSetTagg((uint)(faceUVs.Sum(f => f.Length * 4) + 4), i, faceUVs));
                }
            }

            // Build merged NamedSelections (ODOL NamedSelections + proxies + VertexBoneRef weights + synthesized axes)
            var selections = new List<(string Name, byte[] Points, byte[] Faces)>();
            var selByName = new Dictionary<string, (byte[] Points, byte[] Faces)>(StringComparer.OrdinalIgnoreCase);
            (byte[] Points, byte[] Faces) GetOrCreateSelection(string name)
            {
                if (!selByName.TryGetValue(name, out var pair))
                {
                    pair = (new byte[points.Length], new byte[faces.Length]);
                    selByName[name] = pair;
                    selections.Add((name, pair.Points, pair.Faces));
                }
                return pair;
            }

            if (odolLod.NamedSelections != null)
            {
                var odolPolys = odolLod.Polygons?.Faces;
                uint size3 = odolVersion < LongFaceIndicesVersion ? 8u : 16u;
                uint pad4 = odolVersion < LongFaceIndicesVersion ? 2u : 4u;

                foreach (var selection in odolLod.NamedSelections)
                {
                    var (pointsSelection, facesSelection) = GetOrCreateSelection(selection.Name);

                    if (selection.SelectedVertices != null)
                    {
                        var weights = selection.SelectedVerticesWeights;
                        for (int idx = 0; idx < selection.SelectedVertices.Count; idx++)
                        {
                            int ptIdx = selection.SelectedVertices[idx];
                            if (ptIdx < 0 || ptIdx >= points.Length) continue;

                            if (weights != null && idx < weights.Count)
                            {
                                byte w = weights[idx];
                                if (w == 0) continue;
                                pointsSelection[ptIdx] = w == 255 ? (byte)1 : (byte)(256 - w);
                            }
                            else if (pointsSelection[ptIdx] == 0)
                            {
                                pointsSelection[ptIdx] = 1;
                            }
                        }
                    }

                    if (selection.SelectedFaces != null)
                    {
                        var faceSet = new HashSet<int>(selection.SelectedFaces);
                        for (int i = 0; i < odolFaceIndexMap.Length; i++)
                            if (faceSet.Contains(odolFaceIndexMap[i])) facesSelection[i] = 1;
                    }

                    if (selection.IsSectional && selection.Sections != null && odolLod.Sections != null && odolPolys != null)
                    {
                        var sectionPolySet = new HashSet<int>();
                        foreach (int secIdx in selection.Sections)
                        {
                            if (secIdx < 0 || secIdx >= odolLod.Sections.Length) continue;
                            var sec = odolLod.Sections[secIdx];
                            uint pos = 0u;
                            for (int pIdx = 0; pIdx < odolPolys.Length && pos < sec.FaceUpperIndex; pIdx++)
                            {
                                if (pos >= sec.FaceLowerIndex) sectionPolySet.Add(pIdx);
                                pos += odolPolys[pIdx].VertexIndices.Length == 3 ? size3 : size3 + pad4;
                            }
                        }

                        for (int f = 0; f < odolFaceIndexMap.Length; f++)
                        {
                            if (!sectionPolySet.Contains(odolFaceIndexMap[f])) continue;
                            facesSelection[f] = 1;
                            for (int v = 0; v < faces[f].VertexCount; v++)
                            {
                                int ptIdx = faces[f].Vertices[v].PointIndex;
                                if (ptIdx >= 0 && ptIdx < pointsSelection.Length && pointsSelection[ptIdx] == 0)
                                    pointsSelection[ptIdx] = 1;
                            }
                        }
                    }
                }
            }

            var skelBones = modelInfo?.Skeleton?.SkeletonBoneNames;
            foreach (var prx in reconstructedProxies)
            {
                var (pts, fcs) = GetOrCreateSelection(prx.SelName);
                pts[prx.V0] = 1;
                pts[prx.V1] = 1;
                pts[prx.V2] = 1;
                fcs[prx.FaceIdx] = 1;

                if (prx.BoneIdx >= 0 && skelBones != null && skelBones.Length > 0)
                {
                    int skelIdx = odolLod.SubSkeletonsToSkeleton != null && prx.BoneIdx < odolLod.SubSkeletonsToSkeleton.Length
                        ? odolLod.SubSkeletonsToSkeleton[prx.BoneIdx]
                        : prx.BoneIdx;
                    if (skelIdx >= 0 && skelIdx < skelBones.Length && !string.IsNullOrEmpty(skelBones[skelIdx].BoneName))
                    {
                        var (bPts, _) = GetOrCreateSelection(skelBones[skelIdx].BoneName);
                        bPts[prx.V0] = 1;
                        bPts[prx.V1] = 1;
                        bPts[prx.V2] = 1;
                    }
                }
            }

            if (odolLod.VertexBoneRef != null && skelBones != null && skelBones.Length > 0)
            {
                int vertLimit = System.Math.Min(odolLod.VertexBoneRef.Count, baseVertexCount);
                for (int vIdx = 0; vIdx < vertLimit; vIdx++)
                {
                    var wRef = odolLod.VertexBoneRef[vIdx];
                    if (wRef == null || wRef.Count <= 0 || wRef.Data == null) continue;
                    int nPairs = System.Math.Min(wRef.Count, 4);
                    for (int p = 0; p < nPairs; p++)
                    {
                        byte subBone = wRef.Data[p * 2];
                        byte w = wRef.Data[p * 2 + 1];
                        if (subBone == 0xFF || w == 0) continue;

                        int skelIdx = odolLod.SubSkeletonsToSkeleton != null && subBone < odolLod.SubSkeletonsToSkeleton.Length
                            ? odolLod.SubSkeletonsToSkeleton[subBone]
                            : subBone;
                        if (skelIdx < 0 || skelIdx >= skelBones.Length) continue;

                        string boneName = skelBones[skelIdx].BoneName;
                        if (string.IsNullOrEmpty(boneName)) continue;

                        var (bPts, _) = GetOrCreateSelection(boneName);
                        if (bPts[vIdx] == 0)
                            bPts[vIdx] = w == 255 ? (byte)1 : (byte)(256 - w);
                    }
                }
            }

            foreach (var ax in addedAxes)
            {
                var (pts, _) = GetOrCreateSelection(ax.Name);
                pts[ax.I0] = 1;
                pts[ax.I1] = 1;
            }

            foreach (var sel in selections)
            {
                taggs.Add(new NamedSelectionTagg(sel.Name, sel.Points, sel.Faces));
            }

            // Preserve Geometry LOD #Mass#
            bool isGeometryLod = System.Math.Abs(odolLod.Resolution - GeometryLodResolution) < 1e11f;
            if (modelInfo != null && points.Length > 0 && isGeometryLod)
            {
                if (modelInfo.MassArray != null && modelInfo.MassArray.Length == baseVertexCount)
                {
                    var masses = modelInfo.MassArray;
                    if (points.Length > baseVertexCount)
                    {
                        masses = new float[points.Length];
                        Array.Copy(modelInfo.MassArray, masses, baseVertexCount);
                    }
                    taggs.Add(new MassTagg(masses));
                }
                else if (modelInfo.Mass > 0f)
                {
                    var masses = new float[points.Length];
                    float perPoint = modelInfo.Mass / points.Length;
                    Array.Fill(masses, perPoint);
                    taggs.Add(new MassTagg(masses));
                }
            }

            // Preserve keyframe #Animation# taggs
            if (odolLod.Frames != null && odolLod.Frames.Length > 0)
            {
                foreach (var frame in odolLod.Frames)
                {
                    if (frame?.Point == null || frame.Point.Length != baseVertexCount) continue;
                    var framePts = frame.Point;
                    if (points.Length > baseVertexCount)
                    {
                        framePts = new Vector3P[points.Length];
                        Array.Copy(frame.Point, framePts, baseVertexCount);
                        for (int p = baseVertexCount; p < points.Length; p++)
                            framePts[p] = points[p];
                    }
                    taggs.Add(new AnimationTagg(frame.Time, framePts));
                }
            }

            // Map Properties + reconstruct ModelInfo properties on Geometry LOD
            var existingPropKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (odolLod.NamedProperties != null)
            {
                foreach (var prop in odolLod.NamedProperties)
                {
                    taggs.Add(new PropertyTagg(prop.Item1, prop.Item2));
                    if (!string.IsNullOrEmpty(prop.Item1))
                        existingPropKeys.Add(prop.Item1);
                }
            }

            if (isGeometryLod && modelInfo != null)
            {
                void AddIfMissing(string key, string val)
                {
                    if (existingPropKeys.Add(key))
                        taggs.Add(new PropertyTagg(key, val));
                }

                if (!modelInfo.AutoCenter) AddIfMissing("autocenter", "0");
                if (modelInfo.LockAutoCenter) AddIfMissing("lockautocenter", "1");
                if (!modelInfo.CanOcclude) AddIfMissing("canocclude", "0");
                if (!modelInfo.CanBeOccluded) AddIfMissing("canbeoccluded", "0");
                if (modelInfo.ForceNotAlphaModel) AddIfMissing("forcenotalpha", "1");
                if (!string.IsNullOrEmpty(modelInfo.Class)) AddIfMissing("class", modelInfo.Class);
                if (!string.IsNullOrEmpty(modelInfo.Damage)) AddIfMissing("dammage", modelInfo.Damage);
            }

            // Must add EndOfFile tagg for MLOD validity
            taggs.Add(new EOFTagg());

            return new BIS.P3D.MLOD.P3DM_LOD(odolLod.Resolution, points, normals, faces, taggs);
        }

        /// <summary>
        /// Converts ODOL faces to MLOD faces, triangulating n-gons (5+ vertices).
        /// Returns both the MLOD faces and a mapping from each MLOD face to its
        /// original ODOL face index (for named selection mapping).
        /// </summary>
        private static (Face[] Faces, int[] OdolFaceIndex) ConvertFaces(BIS.P3D.ODOL.LOD odolLod, int odolVersion, Vector3P[] normals)
        {
            var mlodFaces = new List<Face>();
            var odolIndexMap = new List<int>();

            if (odolLod.Sections == null) return (mlodFaces.ToArray(), odolIndexMap.ToArray());
            if (odolLod.Polygons == null) return (mlodFaces.ToArray(), odolIndexMap.ToArray());

            var allFaces = odolLod.Polygons.Faces;
            var uvs = (odolLod.UvSets != null && odolLod.UvSets.Length > 0) ? odolLod.UvSets[0].GetUV() : null;

            bool isShortFaceIndices = odolVersion < LongFaceIndicesVersion;
            uint sizeOfFace3 = isShortFaceIndices ? 8u : 16u;
            uint padOfFace4 = isShortFaceIndices ? 2u : 4u;

            foreach (var section in odolLod.Sections)
            {
                uint position = 0u;
                for (int faceIdx = 0; faceIdx < allFaces.Length && position < section.FaceUpperIndex; faceIdx++)
                {
                    if (position >= section.FaceLowerIndex && position < section.FaceUpperIndex)
                    {
                        var odolFace = allFaces[faceIdx];
                        var convFaces = ConvertOneFace(odolFace, section, odolLod, uvs, normals);
                        foreach (var mf in convFaces)
                        {
                            mlodFaces.Add(mf);
                            odolIndexMap.Add(faceIdx);
                        }
                    }
                    position += sizeOfFace3;
                    if (allFaces[faceIdx].VertexIndices.Length == 4)
                        position += padOfFace4;
                }
            }

            return (mlodFaces.ToArray(), odolIndexMap.ToArray());
        }

        private static Vertex MakeMlodVertex(int vertexIndex, Vector3P[] normals, System.Numerics.Vector2[] uvs)
        {
            int normalIdx = vertexIndex;
            if (normals != null && normalIdx >= normals.Length)
                normalIdx = 0;
            return new Vertex(
                vertexIndex,
                normalIdx,
                (uvs != null && vertexIndex < uvs.Length) ? uvs[vertexIndex].X : 0,
                (uvs != null && vertexIndex < uvs.Length) ? uvs[vertexIndex].Y : 0
            );
        }

        private static List<Face> ConvertOneFace(
            Polygon odolFace, Section section, BIS.P3D.ODOL.LOD odolLod,
            System.Numerics.Vector2[] uvs, Vector3P[] normals)
        {
            var result = new List<Face>();
            var vertexCount = odolFace.VertexIndices.Length;

            string texture = (odolLod.Textures != null && section.TextureIndex >= 0 && section.TextureIndex < odolLod.Textures.Length)
                ? odolLod.Textures[section.TextureIndex] : "";
            string material = (odolLod.Materials != null && section.MaterialIndex >= 0 && section.MaterialIndex < odolLod.Materials.Length)
                ? odolLod.Materials[section.MaterialIndex].MaterialName : (section.Material ?? "");

            if (vertexCount <= 4)
            {
                // ODOL order reversed for MLOD winding convention
                var mlodVertices = new Vertex[4];
                for (int i = 0; i < 4; i++)
                {
                    if (i < vertexCount)
                    {
                        mlodVertices[i] = MakeMlodVertex(
                            odolFace.VertexIndices[vertexCount - 1 - i], normals, uvs);
                    }
                    else
                    {
                        mlodVertices[i] = new Vertex(0, 0, 0, 0);
                    }
                }
                result.Add(new Face(vertexCount, mlodVertices, FaceFlags.DEFAULT, texture, material));
            }
            else
            {
                // Fan-triangulate n-gon. ODOL order: [v0, v1, ..., v_{N-1}].
                // MLOD reverses winding: v_{N-1} becomes the fan center.
                // Triangle k: (v_{N-1}, v_{N-2-k}, v_{N-3-k}) for k = 0..N-3
                for (int tri = 0; tri < vertexCount - 2; tri++)
                {
                    var mlodVertices = new Vertex[4];
                    mlodVertices[0] = MakeMlodVertex(
                        odolFace.VertexIndices[vertexCount - 1], normals, uvs);
                    mlodVertices[1] = MakeMlodVertex(
                        odolFace.VertexIndices[vertexCount - 2 - tri], normals, uvs);
                    mlodVertices[2] = MakeMlodVertex(
                        odolFace.VertexIndices[vertexCount - 3 - tri], normals, uvs);
                    mlodVertices[3] = new Vertex(0, 0, 0, 0);

                    result.Add(new Face(3, mlodVertices, FaceFlags.DEFAULT, texture, material));
                }
            }

            return result;
        }
    }
}
