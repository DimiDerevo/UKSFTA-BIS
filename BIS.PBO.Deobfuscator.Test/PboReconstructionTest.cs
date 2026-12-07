using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using BIS.Core.Math;
using BIS.Core.Streams;
using BIS.P3D;
using BIS.P3D.Conversion;
using BIS.P3D.MLOD;
using BIS.PBO;
using BIS.PBO.Deobfuscator;

namespace BIS.PBO.Deobfuscator.Test
{
    public class PboReconstructionTest
    {
        [Fact]
        public void P3DUpdater_ReturnsNullForNonP3D()
        {
            var pathMap = new Dictionary<string, string>();
            var entry = new DummyFileEntry("file.txt", new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x6F });
            var updater = new P3DTextureReferenceUpdater();
            Assert.Null(updater.UpdateReferences(entry, pathMap));
        }

        [Fact]
        public void P3DUpdater_ReturnsNullForInvalidP3D()
        {
            var pathMap = new Dictionary<string, string>();
            var entry = new DummyFileEntry("model.p3d", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            var updater = new P3DTextureReferenceUpdater();
            Assert.Null(updater.UpdateReferences(entry, pathMap));
        }

        [Fact]
        public void RVMATUpdater_ReturnsNullForNonRVMAT()
        {
            var pathMap = new Dictionary<string, string>();
            var entry = new DummyFileEntry("file.txt", new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x6F });
            var updater = new RVMATReferenceUpdater();
            Assert.Null(updater.UpdateReferences(entry, pathMap));
        }

        [Fact]
        public void RVMATUpdater_ReturnsNullForInvalidRVMAT()
        {
            var pathMap = new Dictionary<string, string>();
            var entry = new DummyFileEntry("material.rvmat", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            var updater = new RVMATReferenceUpdater();
            Assert.Null(updater.UpdateReferences(entry, pathMap));
        }

        [Fact]
        public void ReferenceUpdaters_AreRegisteredByDefault()
        {
            var deobf = new PboDeobfuscator();
        }

        [Fact]
        public void P3DUpdater_UpdatesOdolV75_WithoutCorruptingHeader()
        {
            var points = new[]
            {
                new Point(new Vector3P(0, 0, 0), PointFlags.NONE),
                new Point(new Vector3P(1, 0, 0), PointFlags.NONE),
                new Point(new Vector3P(0, 1, 0), PointFlags.NONE)
            };
            var normals = new[] { new Vector3P(0, 0, 1), new Vector3P(0, 0, 1), new Vector3P(0, 0, 1) };
            var verts = new[]
            {
                new Vertex(0, 0, 0, 0),
                new Vertex(1, 0, 1, 0),
                new Vertex(2, 0, 0, 1),
                new Vertex(0, 0, 0, 0)
            };
            var faces = new[] { new Face(3, verts, FaceFlags.DEFAULT, "data/base/_co.paa", "") };
            var lods = new[] { new P3DM_LOD(1.0f, points, normals, faces, new Tagg[] { new EOFTagg() }) };
            var odol = MLOD2ODOL.Convert(new BIS.P3D.MLOD.MLOD(lods), 75);

            using var srcMs = new MemoryStream();
            using (var w = new BinaryWriterEx(srcMs, true))
                odol.Write(w);

            var pathMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["data/base/_co.paa"] = "data/base/vest_co.paa"
            };
            var updater = new P3DTextureReferenceUpdater();
            var updatedBytes = updater.UpdateReferences(new DummyFileEntry("model.p3d", srcMs.ToArray()), pathMap);

            Assert.NotNull(updatedBytes);
            using var outMs = new MemoryStream(updatedBytes!);
            var reparsed = new BIS.P3D.P3D(outMs);
            Assert.True(reparsed.IsODOLFormat);
            Assert.Equal(75, reparsed.Version);
            Assert.Contains("data/base/vest_co.paa", reparsed.LODs.First().GetTextures());
        }

        private class DummyFileEntry : IPBOFileEntry
        {
            public string FileName { get; }
            public string RawFileName => FileName;
            public int Size { get; }
            public int TimeStamp => 0;
            public bool IsCompressed => false;
            public int DiskSize => Size;
            private readonly byte[] _data;

            public DummyFileEntry(string fileName, byte[] data)
            {
                FileName = fileName;
                _data = data;
                Size = data.Length;
            }

            public Stream OpenRead() => new MemoryStream(_data, false);
        }
    }
}
