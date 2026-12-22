using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RTS.Client
{
    /// <summary>
    /// Reader for the RTSM model format (versions 1 and 2) written by Tools/BlenderModels/kit.py (write_rtsm). It has no Unity
    /// dependency so the format can be checked outside the editor. Positions are already in Unity space.
    /// </summary>
    public sealed class RtsmFile
    {
        public sealed class Part
        {
            public string Name;
            public byte Parent;         // 0 Body, 1 Turret, 2 Rotor, 3 Extra (version 2)
            public byte Kind;           // AnimKind, 0 for the four main parts (version 2)
            public float Param, Phase;  // animation settings (version 2)
            public float[] Pivot = new float[3];
            public float[] Positions;   // xyz per vertex
            public float[] Normals;     // xyz per vertex
            public byte[] Colors;       // rgba per vertex
            public int[] Indices;
            public int VertexCount => Positions.Length / 3;
        }

        public float Height, MuzzleForward, MuzzleHeight;
        public bool RotorVertical, ExtraSpins, Infantry, Floating;
        public int FootW, FootH;
        public readonly List<Part> Parts = new List<Part>();

        public static RtsmFile Read(byte[] data)
        {
            using (var br = new BinaryReader(new MemoryStream(data)))
            {
                if (data.Length < 20 || br.ReadByte() != 'R' || br.ReadByte() != 'T' || br.ReadByte() != 'S' || br.ReadByte() != 'M')
                    throw new InvalidDataException("not an RTSM file");
                int ver = br.ReadByte();
                if (ver != 1 && ver != 2) throw new InvalidDataException("unsupported version " + ver);
                var f = new RtsmFile { Height = br.ReadSingle(), MuzzleForward = br.ReadSingle(), MuzzleHeight = br.ReadSingle() };
                int flags = br.ReadByte();
                f.RotorVertical = (flags & 1) != 0; f.ExtraSpins = (flags & 2) != 0; f.Infantry = (flags & 4) != 0; f.Floating = (flags & 8) != 0;
                f.FootW = br.ReadByte(); f.FootH = br.ReadByte();
                int parts = br.ReadByte();
                for (int pi = 0; pi < parts; pi++)
                {
                    var p = new Part();
                    p.Name = Encoding.ASCII.GetString(br.ReadBytes(br.ReadByte()));
                    if (ver >= 2)
                    {
                        p.Parent = br.ReadByte(); p.Kind = br.ReadByte(); p.Param = br.ReadSingle(); p.Phase = br.ReadSingle();
                        if (p.Parent > 3) throw new InvalidDataException("bad parent " + p.Parent);
                    }
                    for (int k = 0; k < 3; k++) p.Pivot[k] = br.ReadSingle();
                    int vc = br.ReadInt32();
                    if (vc <= 0 || vc > 4_000_000) throw new InvalidDataException("bad vertex count " + vc);
                    p.Positions = new float[vc * 3]; p.Normals = new float[vc * 3]; p.Colors = new byte[vc * 4];
                    for (int i = 0; i < vc; i++)
                    {
                        for (int k = 0; k < 3; k++) p.Positions[i * 3 + k] = br.ReadSingle();
                        for (int k = 0; k < 3; k++) p.Normals[i * 3 + k] = br.ReadSingle();
                        for (int k = 0; k < 4; k++) p.Colors[i * 4 + k] = br.ReadByte();
                    }
                    int ic = br.ReadInt32();
                    if (ic <= 0 || ic % 3 != 0) throw new InvalidDataException("bad index count " + ic);
                    p.Indices = new int[ic];
                    bool wide = vc > 65535;
                    for (int i = 0; i < ic; i++)
                    {
                        int t = wide ? br.ReadInt32() : br.ReadUInt16();
                        if (t >= vc) throw new InvalidDataException("index out of range");
                        p.Indices[i] = t;
                    }
                    // Triangles are stored in Blender's winding order. Swapping Y and Z on export mirrored the geometry, so
                    // reverse them: Unity then sees the outside as the front and the shaders light it from the right side.
                    for (int i = 0; i < ic; i += 3) { int t = p.Indices[i + 1]; p.Indices[i + 1] = p.Indices[i + 2]; p.Indices[i + 2] = t; }
                    f.Parts.Add(p);
                }
                if (f.Parts.Count == 0) throw new InvalidDataException("no parts");
                if (br.BaseStream.Position != data.Length) throw new InvalidDataException("trailing data");
                return f;
            }
        }
    }
}
