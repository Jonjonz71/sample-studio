using System.Diagnostics;
using System.Media;
using System.Text.Json;
using System.Globalization;
using static System.Math;
using Complex = System.Numerics.Complex;
record Clip(byte[] Data, int Start, int End, int Root, string Source, int Beats = 8);
static partial class Audio
{
    public const int Rate = 48000;
    public static string[] Names = "C Db D Eb E F Gb G Ab A Bb B".Split(' '), Types = { "", "m", "7" };
    public static int[] Roots = { 0, 7, 2, 9, 4, 5, 10 };
    public static string FF = File.Exists(Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe")) ? Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe") : "ffmpeg.exe";
    static byte[] Run(byte[] input, params string[] args)
    {
        var p = new ProcessStartInfo(FF) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in new[] { "-v", "error" }.Concat(args).Concat(new[] { "-ac", "2", "-ar", "48000", "-f", "f32le", "pipe:1" })) p.ArgumentList.Add(a);
        using var proc = Process.Start(p); var err = proc.StandardError.ReadToEndAsync();
        var send = Task.Run(() => { using var s = proc.StandardInput.BaseStream; if (input != null) s.Write(input); });
        using var ms = new MemoryStream(); proc.StandardOutput.BaseStream.CopyTo(ms); proc.WaitForExit();
        if (proc.ExitCode != 0) throw new Exception(err.Result); send.Wait(); return ms.ToArray();
    }
    public static byte[] Read(string path) => Run(null, "-i", path, "-vn", "-t", "600");
    public static (int root, int kind, string key, string strength) Detect(byte[] x, int start, int end)
    {
        const int N = 4096; if (end - start < N * 4) return (-1, -1, "unknown", "Clip too short"); var bass = new double[12]; var chroma = new double[12]; var f = new Complex[N];
        for (int pos = start; pos + N * 4 <= end; pos += Max(4096, (end - start) / 72))
        {
            for (int i = 0; i < N; i++) f[i] = Filtered(x, pos + 4 * i) * (.5 - .5 * Cos(2 * PI * i / N));
            for (int i = 1, j = 0; i < N; i++) { int b = N / 2; while ((j & b) != 0) { j ^= b; b >>= 1; } j |= b; if (i < j) (f[i], f[j]) = (f[j], f[i]); }
            for (int len = 2; len <= N; len *= 2) { var w = Complex.FromPolarCoordinates(1, -2 * PI / len); for (int i = 0; i < N; i += len) { Complex m = 1; for (int j = 0; j < len / 2; j++, m *= w) { var t = m * f[i + j + len / 2]; f[i + j + len / 2] = f[i + j] - t; f[i + j] += t; } } }
            for (int i = 15; i < 400; i++)
            {
                double v = f[i].Magnitude, l = f[i - 1].Magnitude, h = f[i + 1].Magnitude;
                if (v < l || v < h || v < .0001) continue;
                double bin = i + .5 * (l - h) / (l + h - 2 * v - 1e-9);
                int pc = (int)Round(69 + 12 * Log2(bin * Rate / (4.0 * N * 440))) % 12;
                chroma[pc] += Pow(v, 1.12);
                if (bin < 49.6) bass[pc] += Pow(v, 1.25);
            }
        }
        double C(int i) => chroma[i % 12] / (1e-6 + chroma.Max());
        double B(int i) => bass[i % 12] / (1e-6 + bass.Max());
        int r = Enumerable.Range(0, 12).MaxBy(i => .74 * C(i) + .81 * C(i + 7) + .72 * Max(C(i + 3), C(i + 4)) + .18 * C(i + 10) + .28 * Min(C(i + 4), C(i + 10)) + .9 * B(i) + .24 * B(i + 7));
        int kind = C(r + 3) > C(r + 4) ? 1 : C(r + 10) > .52 * Max(C(r), C(r + 4)) && C(r + 10) > C(r + 11) ? 2 : 0;
        double[][] profiles = { new[] { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 }, new[] { 6.33, 2.68, 3.52, 5.38, 2.6, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 } };
        int k = Enumerable.Range(0, 24).MaxBy(j => Enumerable.Range(0, 12).Sum(i => C(i + j) * (profiles[j / 12][i] - profiles[j / 12].Average())));
        if (chroma.Sum() < .01) return (-1, -1, "unknown", "No clear pitch"); return (r, kind, chroma.Sum() < .01 ? "unknown" : Names[k % 12] + (k >= 12 ? " minor" : " major"), $"M3 {C(r + 4):P0}  m3 {C(r + 3):P0}  b7 {C(r + 10):P0}");
    }
}
static class Midi
{
    public static byte[] Make(double bpm)
    {
        int us = (int)Round(60000000 / bpm); List<byte> tr = new() { 0, 255, 81, 3, (byte)(us >> 16), (byte)(us >> 8), (byte)us };
        for (int bar = 0; bar < 24; bar++) for (int beat = 0; beat < 4; beat++)
            {
                int kind = bar / 4 % 3; int[] notes = { 36, 60, kind == 1 ? 63 : 64, 67, kind == 2 ? 70 : 72 };
                foreach (int n in notes) tr.AddRange(new byte[] { 0, 144, (byte)n, (byte)(beat == 0 ? 92 : 70) });
                foreach (int n in notes) tr.AddRange(new byte[] { (byte)(n == 36 ? 96 : 0), 128, (byte)n, 0 });
            }
        tr.AddRange(new byte[] { 0, 255, 47, 0 }); return new byte[] { 77, 84, 104, 100, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, 77, 84, 114, 107, 0, 0, (byte)(tr.Count >> 8), (byte)tr.Count }.Concat(tr).ToArray();
    }
}
record Cut(int Index, int Start, int End, int Root, string File, int Beats = 8);
record Project(string Name, double Tempo, int Kind, int Target, Cut[] Cuts, string Feel)
{
    public static void Save(string path, string name, double bpm, int kind, int target, Clip[] clips, string feel)
    {
        var unique = new List<byte[]>(); var cuts = clips.Select(c =>
        {
            if (c == null) return null;
            if (!unique.Contains(c.Data)) unique.Add(c.Data);
            return new Cut(unique.IndexOf(c.Data), c.Start, c.End, c.Root, Path.GetFileName(c.Source), c.Beats);
        }).ToArray();
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var z = System.IO.Compression.ZipFile.Open(temp, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var s = z.CreateEntry("session.json").Open()) JsonSerializer.Serialize(s, new Project(name, bpm, kind, target, cuts, feel));
                for (int i = 0; i < unique.Count; i++) { using var stream = z.CreateEntry($"{i}.f32", System.IO.Compression.CompressionLevel.Fastest).Open(); stream.Write(unique[i]); }
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static (Project p, Clip[] clips) Load(string path)
    {
        using var z = System.IO.Compression.ZipFile.OpenRead(path);
        using var stream = z.GetEntry("session.json").Open(); var p = JsonSerializer.Deserialize<Project>(stream);
        if (p.Cuts.Length != 4 || p.Tempo < 50 || p.Tempo > 200 || p.Kind is < 0 or > 2 || p.Target is < 0 or > 11) throw new InvalidDataException();
        var buffers = new Dictionary<int, byte[]>();
        var clips = p.Cuts.Select(c =>
        {
            if (c == null) return null;
            bool legacy = z.GetEntry($"{c.Index}.f32") == null;
            if (!buffers.ContainsKey(c.Index))
            {
                var e = z.GetEntry($"{c.Index}." + (legacy ? "pcm" : "f32")) ?? throw new InvalidDataException();
                if (e.Length > 600 * (legacy ? 176400 : 384000) || e.Length % (legacy ? 4 : 8) != 0) throw new InvalidDataException();
                using var entry = e.Open(); var raw = new byte[(int)e.Length]; entry.ReadExactly(raw); buffers.Add(c.Index, legacy ? Audio.Legacy(raw) : raw);
            }
            var x = buffers[c.Index];
            if (legacy)
            {
                int a = (int)Round(c.Start * 48000.0 / 44100), len = (int)Round((c.End - c.Start) * 48000.0 / 44100);
                if (Abs(len - 48000 * 480 / p.Tempo) < 2) len = (int)Round(48000 * 480 / p.Tempo);
                c = c with { Start = a, End = Min(a + len, x.Length / 8) };
            }
            if (c.Start < 0 || c.End <= c.Start || c.End > x.Length / 8 || c.Root is < 0 or > 11) throw new InvalidDataException();
            return new Clip(x, c.Start, c.End, c.Root, c.File, c.Beats is 2 or 4 ? c.Beats : 8);
        }).ToArray(); return (p, clips);
    }
}



