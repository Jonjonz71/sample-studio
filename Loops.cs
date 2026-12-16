static partial class Audio
{
    public static int Length(double bpm, int beats) => (int)Math.Round(Rate * 60.0 * beats / bpm);
    public static Clip Fill(Clip c, double bpm)
    {
        int count = c.End - c.Start, total = Length(bpm, 8);
        if (c.Beats is not (2 or 4 or 8) || count != Length(bpm, c.Beats)) throw new Exception("Tempo changed. Recall and recapture the slots at the new BPM.");
        if (c.Beats == 8) return c;
        var output = new byte[total * 8];
        for (int i = 0; i < 8 / c.Beats; i++)
        {
            // Round each boundary independently so fractional beat lengths never accumulate drift.
            int a = Length(bpm, i * c.Beats), n = Length(bpm, (i + 1) * c.Beats) - a;
            Buffer.BlockCopy(c.Data, 8 * c.Start, output, a * 8, 8 * Math.Min(count, n));
            if (n > count) Buffer.BlockCopy(output, 8 * (a + count - 1), output, 8 * (a + count), 8 * (n - count));
            // Short raised-cosine ramps connect both sides at zero without changing the tempo.
            var pcm = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(output.AsSpan(a * 8, n * 8));
            for (int j = 0; j < 96; j++)
            {
                float gain = (float)(.5 - .5 * Math.Cos(Math.PI * j / 95));
                for (int k = 0; k < 2; k++) { pcm[j * 2 + k] *= gain; pcm[2 * (n - 1 - j) + k] *= gain; }
            }
        }
        return new Clip(output, 0, total, c.Root, c.Source);
    }
    public static string Changes(Clip c, double bpm)
    {
        int n = c.End - c.Start;
        if (n < 32768) return "Too short to check for chord changes.";
        int windows = Math.Clamp((int)Math.Round(n * bpm / (60 * Rate)), 2, 16);
        windows = Math.Min(windows, n / 16384);
        var chords = new List<(int root, int kind, int pos)>();
        for (int i = 0; i < windows; i++)
        {
            int a = c.Start + (int)((long)n * i / windows), b = c.Start + (int)((long)n * (i + 1) / windows);
            var q = Detect(c.Data, a, b);
            if (q.root >= 0) chords.Add((q.root, q.kind, a));
        }
        if (chords.Count < 2) return "No clear chord comparison. Check by ear.";
        var stable = chords.GroupBy(x => (x.root, x.kind)).Where(g => g.Count() >= (windows >= 5 ? 2 : 1)).Select(g => g.First()).OrderBy(x => x.pos).ToList();
        if (stable.Count < 2) return "";
        var first = stable[0]; var second = stable[1];
        string Name((int root, int kind, int pos) c) => Names[c.root] + Types[c.kind];
        return $"Possible chord change: {Name(first)} to {Name(second)} near {second.pos / (double)Rate:F2} s. Listen or try a shorter crop.";
    }
}
