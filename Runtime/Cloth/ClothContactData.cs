using System;
using System.IO;
using System.IO.Compression;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// What a garment's cloth meets besides the body's solids, made in the Editor and kept with the character
    /// (<see cref="ZettaClothData.Contact"/>): the skin it lies on, what lies on it (a belt, a pouch, a cape), and which place on
    /// each every handle was made over. So a game needs no mesh of the body to be readable, and spends no time working it out.
    ///
    /// Kept packed: these are a hundred thousand numbers, which Unity would write as a line of text each. Places and shares are
    /// kept to a 65,535th of their range (a few hundredths of a millimetre), and the whole is deflated.
    /// </summary>
    public sealed class ClothContactData
    {
        const byte Version = 1;

        public ClothSkinData Under, Over;
        public ClothTiesData UnderTies, OverTies;

        /// <summary>Empty where there is no skin near the garment.</summary>
        public byte[] Pack()
        {
            if (Under == null) return Array.Empty<byte>();
            using (var stream = new MemoryStream())
            {
                stream.WriteByte(Version);
                using (var to = new BinaryWriter(new DeflateStream(stream, CompressionLevel.Optimal, true)))
                {
                    Write(to, Under, UnderTies);
                    to.Write(Over != null);
                    if (Over != null) Write(to, Over, OverTies);
                }
                return stream.ToArray();
            }
        }

        /// <summary>Null for an empty one, or one of another version.</summary>
        public static ClothContactData Unpack(byte[] packed)
        {
            if (packed == null || packed.Length == 0 || packed[0] != Version) return null;
            using (var from = new BinaryReader(new DeflateStream(new MemoryStream(packed, 1, packed.Length - 1), CompressionMode.Decompress)))
            {
                var data = new ClothContactData();
                Read(from, out data.Under, out data.UnderTies);
                if (from.ReadBoolean()) Read(from, out data.Over, out data.OverTies);
                return data;
            }
        }

        static void Write(BinaryWriter to, ClothSkinData skin, ClothTiesData ties)
        {
            to.Write(skin.way);
            to.Write(skin.spacing);
            foreach (var list in new[] { skin.rest, skin.normal, skin.share, skin.cornerRest, skin.cornerShare }) WriteRough(to, list);
            foreach (var list in new[] { ties.off, ties.rise }) Write(to, list);
            // How many are beside each point, not where each one's begin: small numbers, much alike.
            var many = new int[skin.start.Length];
            for (var i = 1; i < many.Length; i++) many[i] = skin.start[i] - skin.start[i - 1];
            foreach (var list in new[] { skin.limb, many, skin.beside, skin.between, skin.cornerPoint, skin.cornerBone, skin.rangeTo, skin.rangeDrawn, ties.made, ties.limb }) Write(to, list);
        }

        static void Read(BinaryReader from, out ClothSkinData skin, out ClothTiesData ties)
        {
            skin = new ClothSkinData { way = from.ReadInt32(), spacing = from.ReadDouble() };
            ties = new ClothTiesData();
            skin.rest = Rough(from);
            skin.normal = Rough(from);
            skin.share = Rough(from);
            skin.cornerRest = Rough(from);
            skin.cornerShare = Rough(from);
            ties.off = Floats(from);
            ties.rise = Floats(from);
            skin.limb = Ints(from);
            skin.start = Ints(from);
            for (var i = 1; i < skin.start.Length; i++) skin.start[i] += skin.start[i - 1];
            skin.beside = Ints(from);
            skin.between = Ints(from);
            skin.cornerPoint = Ints(from);
            skin.cornerBone = Ints(from);
            skin.rangeTo = Ints(from);
            skin.rangeDrawn = Ints(from);
            ties.made = Ints(from);
            ties.limb = Ints(from);
        }

        static void Write(BinaryWriter to, float[] list)
        {
            var bytes = new byte[list.Length * 4];
            Buffer.BlockCopy(list, 0, bytes, 0, bytes.Length);
            to.Write(list.Length);
            to.Write(bytes);
        }

        static float[] Floats(BinaryReader from)
        {
            var list = new float[from.ReadInt32()];
            Buffer.BlockCopy(from.ReadBytes(list.Length * 4), 0, list, 0, list.Length * 4);
            return list;
        }

        /// <summary>Each to a 65,535th of the way from the least of them to the most. The two ends (0 and 1, for shares) stay as they are.</summary>
        static void WriteRough(BinaryWriter to, float[] list)
        {
            float least = 0, most = 0;
            foreach (var value in list)
            {
                least = Math.Min(least, value);
                most = Math.Max(most, value);
            }
            to.Write(list.Length);
            to.Write(least);
            to.Write(most);
            var step = most > least ? 65535 / ((double)most - least) : 0;
            // The high halves, then the low ones: neighbours are alike in the first.
            var bytes = new byte[list.Length * 2];
            for (var i = 0; i < list.Length; i++)
            {
                var at = (int)Math.Round((list[i] - (double)least) * step);
                bytes[i] = (byte)(at >> 8);
                bytes[list.Length + i] = (byte)at;
            }
            to.Write(bytes);
        }

        static float[] Rough(BinaryReader from)
        {
            var list = new float[from.ReadInt32()];
            double least = from.ReadSingle();
            var step = (from.ReadSingle() - least) / 65535;
            var bytes = from.ReadBytes(list.Length * 2);
            for (var i = 0; i < list.Length; i++) list[i] = (float)(least + ((bytes[i] << 8) | bytes[list.Length + i]) * step);
            return list;
        }

        /// <summary>Whole numbers from -1 up, each in as many bytes as the largest needs.</summary>
        static void Write(BinaryWriter to, int[] list)
        {
            var most = 0;
            foreach (var value in list) most = Math.Max(most, value + 1);
            var wide = most < 256 ? 1 : most < 65536 ? 2 : 4;
            to.Write(list.Length);
            to.Write((byte)wide);
            foreach (var value in list)
            {
                if (wide == 1) to.Write((byte)(value + 1));
                else if (wide == 2) to.Write((ushort)(value + 1));
                else to.Write(value + 1);
            }
        }

        static int[] Ints(BinaryReader from)
        {
            var list = new int[from.ReadInt32()];
            var wide = from.ReadByte();
            var bytes = from.ReadBytes(list.Length * wide);
            for (var i = 0; i < list.Length; i++)
            {
                var o = i * wide;
                list[i] = (wide == 1 ? bytes[o] : wide == 2 ? bytes[o] | (bytes[o + 1] << 8) : bytes[o] | (bytes[o + 1] << 8) | (bytes[o + 2] << 16) | (bytes[o + 3] << 24)) - 1;
            }
            return list;
        }
    }
}
