using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using BIS.Core.Streams;
using BIS.Core.Math;

namespace BIS.RTM
{
    public class RTM
    {
        public Vector3P Displacement { get; private set; }
        public string[] BoneNames { get; private set; }
        public float[] FrameTimes { get; private set; }
        public Matrix4P[,] FrameTransforms { get; private set; }
        public List<KeyValuePair<string, string>> MetaData { get; } = new List<KeyValuePair<string, string>>();
        public List<(float Time, string Name, string Value)> Keystones { get; } = new List<(float Time, string Name, string Value)>();

        public RTM(
            Vector3P displacement,
            string[] boneNames,
            float[] frameTimes,
            Matrix4P[,] frameTransforms,
            IEnumerable<KeyValuePair<string, string>>? metaData = null,
            IEnumerable<(float Time, string Name, string Value)>? keystones = null)
        {
            Displacement = displacement;
            BoneNames = boneNames ?? Array.Empty<string>();
            FrameTimes = frameTimes ?? Array.Empty<float>();
            FrameTransforms = frameTransforms ?? new Matrix4P[0, 0];
            if (metaData != null) MetaData.AddRange(metaData);
            if (keystones != null) Keystones.AddRange(keystones);
        }

        public RTM(string fileName) : this(File.OpenRead(fileName)) { }

        public RTM(Stream stream)
        {
            var input = new BinaryReaderEx(stream);
            Read(input);
            input.Close();
        }

        private void Read(BinaryReaderEx input)
        {
            var sig = input.ReadAscii(8);
            if (sig == "RTM_MDAT")
            {
                ReadMdat(input);
                sig = input.ReadAscii(8);
            }
            if (sig == "RTM_0101")
            {
                ReadRTM(input);
                return;
            }
            throw new FormatException("No RTM signature found");
        }

        private void ReadMdat(BinaryReaderEx input)
        {
            int nMeta = input.ReadInt32();
            for (int i = 0; i < nMeta; i++)
            {
                string key = ReadLAsciiz(input);
                string val = ReadLAsciiz(input);
                MetaData.Add(new KeyValuePair<string, string>(key, val));
            }
            int nKeystones = input.ReadInt32();
            for (int i = 0; i < nKeystones; i++)
            {
                float time = input.ReadSingle();
                string name = ReadLAsciiz(input);
                string val = ReadLAsciiz(input);
                Keystones.Add((time, name, val));
            }
        }

        private static string ReadLAsciiz(BinaryReaderEx input)
        {
            byte len = input.ReadByte();
            return len == 0 ? string.Empty : Encoding.UTF8.GetString(input.ReadBytes(len));
        }

        private static void WriteLAsciiz(BinaryWriterEx output, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            int len = Math.Min(bytes.Length, 255);
            output.Write((byte)len);
            if (len > 0) output.Write(bytes, 0, len);
        }

        private void Write(BinaryWriterEx output)
        {
            if (MetaData.Count > 0 || Keystones.Count > 0)
            {
                output.WriteAscii("RTM_MDAT", 8);
                output.Write(MetaData.Count);
                foreach (var kvp in MetaData)
                {
                    WriteLAsciiz(output, kvp.Key);
                    WriteLAsciiz(output, kvp.Value);
                }
                output.Write(Keystones.Count);
                foreach (var ks in Keystones)
                {
                    output.Write(ks.Time);
                    WriteLAsciiz(output, ks.Name);
                    WriteLAsciiz(output, ks.Value);
                }
            }

            output.WriteAscii("RTM_0101", 8);
            Displacement.Write(output);

            var nFrames = FrameTimes.Length;
            var nBones = BoneNames.Length;

            output.Write(nFrames);
            output.Write(nBones);

            for (int i = 0; i < nBones; i++)
                output.WriteAscii(BoneNames[i], 32);

            for (int frame = 0; frame < nFrames; frame++)
            {
                output.Write(FrameTimes[frame]);
                for (int b = 0; b < nBones; b++)
                {
                    output.WriteAscii(BoneNames[b], 32);
                    FrameTransforms[frame, b].Write(output);
                }
            }
        }

        private void ReadRTM(BinaryReaderEx input)
        {
            Displacement = new Vector3P(input);
            var nFrames = input.ReadInt32();

            BoneNames = input.ReadArray(inp => inp.ReadAscii(32));

            var nBones = BoneNames.Length;

            FrameTimes = new float[nFrames];
            FrameTransforms = new Matrix4P[nFrames, nBones];
            for (int frame = 0; frame < nFrames; frame++)
            {
                FrameTimes[frame] = input.ReadSingle();
                for (int b = 0; b < nBones; b++)
                {
                    input.ReadAscii(32); //redundand boneName
                    FrameTransforms[frame, b] = new Matrix4P(input);
                }
            }
        }

        public void Write(Stream stream)
        {
            var output = new BinaryWriterEx(stream);
            Write(output);
        }

        public void WriteToFile(string file)
        {
            using var fs = File.Create(file);
            var output = new BinaryWriterEx(fs);
            Write(output);
        }
    }
}
