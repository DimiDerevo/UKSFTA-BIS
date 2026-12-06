using System;
using System.Collections.Generic;
using System.Text;
using BIS.Core.Streams;

namespace BIS.Core.Math
{
    public class TransformP
    {
        private readonly QuaternionP quaternion;
        private readonly Vector3P vector;

        public QuaternionP Quaternion => quaternion;
        public Vector3P Translation => vector;

        public TransformP(QuaternionP quaternion, Vector3P vector)
        {
            this.quaternion = quaternion;
            this.vector = vector;
        }

        public Matrix4P ToLocalMatrix()
        {
            float qx = quaternion.X, qy = quaternion.Y, qz = quaternion.Z, qw = quaternion.W;
            float lenSq = qx * qx + qy * qy + qz * qz + qw * qw;
            if (lenSq < 1e-12f)
            {
                return new Matrix4P(new System.Numerics.Matrix4x4(
                    1f, 0f, 0f, 0f,
                    0f, 1f, 0f, 0f,
                    0f, 0f, 1f, 0f,
                    vector.X, vector.Y, vector.Z, 1f));
            }
            float invLen = 1f / MathF.Sqrt(lenSq);
            float x = qx * invLen, y = qy * invLen, z = qz * invLen, w = qw * invLen;

            return new Matrix4P(new System.Numerics.Matrix4x4(
                1f - 2f * (y * y + z * z), 2f * (x * y - w * z), 2f * (x * z + w * y), 0f,
                2f * (x * y + w * z), 1f - 2f * (x * x + z * z), 2f * (y * z - w * x), 0f,
                2f * (x * z - w * y), 2f * (y * z + w * x), 1f - 2f * (x * x + y * y), 0f,
                vector.X, vector.Y, vector.Z, 1f));
        }

        public static TransformP Read(BinaryReaderEx input)
        {
            var quaternion = QuaternionP.ReadCompressed(input);
            var x = new ShortFloat(input.ReadUInt16());
            var y = new ShortFloat(input.ReadUInt16());
            var z = new ShortFloat(input.ReadUInt16());
            var vector = new Vector3P((float)x.DoubleValue, (float)y.DoubleValue, (float)z.DoubleValue);

            return new TransformP(quaternion, vector);
        }
    }
}
