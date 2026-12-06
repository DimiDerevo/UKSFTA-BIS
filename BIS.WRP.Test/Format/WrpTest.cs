using System;
using System.IO;
using BIS.Core.Streams;
using Xunit;

namespace BIS.WRP.Test
{
    public class WrpTest
    {
        [Fact]
        public void Constructor_Default_IsNotNull()
        {
            var wrp = new AnyWrp();
            Assert.NotNull(wrp);
        }

        [Fact]
        public void Read_UnknownSignature_ThrowsInvalidOperationException()
        {
            using var ms = new MemoryStream();
            var writer = new BinaryWriterEx(ms);
            writer.WriteAscii("XXXX", 4);
            writer.Flush();
            ms.Position = 0;

            var wrp = new AnyWrp();
            Assert.Throws<InvalidOperationException>(() => wrp.Read(new BinaryReaderEx(ms)));
        }

        [Fact]
        public void Read_EmptyStream_Throws()
        {
            using var ms = new MemoryStream();
            var reader = new BinaryReaderEx(ms);

            var wrp = new AnyWrp();
            Assert.ThrowsAny<Exception>(() => wrp.Read(reader));
        }

        [Fact]
        public void Read_OPRW_TooShort_Throws()
        {
            // OPRW signature without enough data for version check
            using var ms = new MemoryStream();
            var writer = new BinaryWriterEx(ms);
            writer.WriteAscii("OPRW", 4);
            writer.Write(3); // version < 10 should throw NotSupportedException
            writer.Flush();
            ms.Position = 0;

            var wrp = new AnyWrp();
            Assert.Throws<NotSupportedException>(() => wrp.Read(new BinaryReaderEx(ms)));
        }

        [Fact]
        public void Read_8WVR_TooShort_Throws()
        {
            // 8WVR signature (EditableWrp) without enough data
            using var ms = new MemoryStream();
            var writer = new BinaryWriterEx(ms);
            writer.WriteAscii("8WVR", 4);
            writer.Flush();
            ms.Position = 0;

            var wrp = new AnyWrp();
            Assert.ThrowsAny<Exception>(() => wrp.Read(new BinaryReaderEx(ms)));
        }

        [Fact]
        public void GetEditableWrp_BeforeRead_ReturnsNull()
        {
            var wrp = new AnyWrp();
            var editable = wrp.GetEditableWrp();
            Assert.Null(editable);
        }

        [Fact]
        public void EditableWrp_WriteAndRead_RoundtripsCleanly()
        {
            var src = new EditableWrp
            {
                LandRangeX = 2,
                LandRangeY = 2,
                TerrainRangeX = 2,
                TerrainRangeY = 2,
                CellSize = 10f,
                Elevation = new[] { 1f, 2f, 3f, 4f },
                MaterialIndex = new ushort[] { 0, 1, 0, 1 },
                MatNames = new[] { "", "a3\\map_vr\\data\\vr.rvmat" },
            };
            src.Objects.Add(new EditableWrpObject
            {
                Model = "a3\\structures_f\\house.p3d",
                ObjectID = 42,
                Transform = new BIS.Core.Math.Matrix4P(System.Numerics.Matrix4x4.Identity),
            });
            src.Objects.Add(EditableWrpObject.Dummy);

            using var ms = new MemoryStream();
            using (var bw = new BinaryWriterEx(ms, true))
                src.Write(bw);
            ms.Position = 0;

            var dst = new EditableWrp(ms);
            Assert.Equal(2, dst.LandRangeX);
            Assert.Equal(10f, dst.CellSize);
            Assert.Equal(2, dst.MatNames.Length);
            Assert.Equal(string.Empty, dst.MatNames[0]);
            Assert.Equal("a3\\map_vr\\data\\vr.rvmat", dst.MatNames[1]);
            Assert.Equal(1, dst.ObjectsCount);
            Assert.Equal(42, dst.Objects[0].ObjectID);
            Assert.False(float.IsNaN(dst.Objects[1].Transform.Matrix.M11));
        }
    }
}
