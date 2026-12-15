/// <summary>Reads the corpus WAV files: 16 kHz mono, 32-bit float (as `say --data-format=LEF32@16000` writes) or 16-bit PCM.</summary>
public static class Wav
{
    public static float[] Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int pos = 12, format = 0, bits = 0, channels = 0, rate = 0;
        while (pos + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
            int size = BitConverter.ToInt32(bytes, pos + 4);
            int body = pos + 8;
            if (id == "fmt ")
            {
                format = BitConverter.ToUInt16(bytes, body);
                channels = BitConverter.ToUInt16(bytes, body + 2);
                rate = BitConverter.ToInt32(bytes, body + 4);
                bits = BitConverter.ToUInt16(bytes, body + 14);
                if (format == 0xFFFE) format = BitConverter.ToUInt16(bytes, body + 24);
            }
            else if (id == "data")
            {
                if (channels != 1 || rate != 16_000) throw new InvalidDataException($"{path}: {channels} ch, {rate} Hz");
                size = Math.Min(size, bytes.Length - body);
                if (format == 3 && bits == 32)
                {
                    var f = new float[size / 4];
                    Buffer.BlockCopy(bytes, body, f, 0, f.Length * 4);
                    return f;
                }
                if (format == 1 && bits == 16)
                {
                    var f = new float[size / 2];
                    for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(bytes, body + 2 * i) / 32768f;
                    return f;
                }
                throw new InvalidDataException($"{path}: format {format}, {bits} bits");
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException($"{path}: no data chunk");
    }

    /// <summary>Writes 16 kHz mono 32-bit float, the format Read takes first.</summary>
    public static void Write(string path, float[] samples)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 4); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)3); w.Write((short)1); w.Write(16_000); w.Write(64_000); w.Write((short)4); w.Write((short)32);
        w.Write("data"u8); w.Write(samples.Length * 4);
        foreach (var x in samples) w.Write(x);
    }
}
