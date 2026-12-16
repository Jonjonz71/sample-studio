using static System.Math;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Diagnostics;
static partial class Audio
{
    public static void CleanStaging(string parent)
    {
        if (!Directory.Exists(parent)) return;
        foreach (var dir in Directory.EnumerateDirectories(parent, "_studio*"))
        {
            try
            {
                string leaf = Path.GetFileName(dir);
                if (leaf.Length != 39 || !Guid.TryParseExact(leaf.Substring(7), "N", out _) || File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) continue;
                string marker = Path.Combine(dir, ".studio-pending");
                if (!File.Exists(marker) || File.GetLastWriteTimeUtc(marker) > DateTime.UtcNow.AddDays(-2) || File.ReadAllText(marker) != leaf) continue;
                var entries = Directory.GetFileSystemEntries(dir);
                var allowed = Enumerable.Range(0, 21).Select(i => $"{i + 1:D2}_{Names[Roots[i / 3]]}{Types[i % 3]}.wav").Concat(new[] { "rhythm.json", "Levels.csv", ".studio-pending" }).ToHashSet();
                if (entries.Any(x => !allowed.Contains(Path.GetFileName(x)) || File.GetAttributes(x).HasFlag(FileAttributes.ReparsePoint) || Directory.Exists(x))) continue;
                foreach (var path in entries.Where(x => x != marker)) File.Delete(path);
                File.Delete(marker); Directory.Delete(dir);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    public static string Check()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(FF, "-hide_banner -filters") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            string s = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            return s.Contains("rubberband") ? "" : "This FFmpeg is missing the rubberband filter. See F1.";
        }
        catch { return "FFmpeg missing. Install a full FFmpeg build with Rubber Band and restart. See F1."; }
    }
    public static byte[] Legacy(byte[] data) => Run(data, "-f", "s16le", "-ar", "44100", "-ac", "2", "-i", "pipe:0");
    static double Sample(byte[] x, int i) => (BitConverter.ToSingle(x, 8 * i) + BitConverter.ToSingle(x, 8 * i + 4)) * .5;
    static readonly double[] taps = { 0.001913921480867026, 0.002672935656681368, 0.0026413051031757367, -0.0004753307072326424, -0.008416370486439399, -0.018929414582663954, -0.024110347069072613, -0.012923643766830657, 0.022484090125225502, 0.08019289116333307, 0.14622889756444973, 0.19907517552995765, 0.21929177997709856, 0.19907517552995768, 0.14622889756444973, 0.08019289116333307, 0.02248409012522551, -0.012923643766830663, -0.024110347069072613, -0.01892941458266396, -0.008416370486439409, -0.0004753307072326424, 0.0026413051031757375, 0.00267293565668137, 0.001913921480867026 };
    static double Filtered(byte[] x, int i)
    {
        double y = 0; for (int j = 0; j < taps.Length; j++) y += Sample(x, Clamp(i + j - 12, 0, x.Length / 8 - 1)) * taps[j]; return y;
    }
    // Forward and reverse Butterworth sections keep transient positions intact.
    static double[] Attack(byte[] raw, int start, int length, int hop)
    {
        var v = new double[length]; for (int i = 0; i < length; i++) v[i] = Sample(raw, start + i);
        for (int pass = 0; pass < 2; pass++)
        {
            var f0 = new Filter(0.09612201716954163, 0.19224403433908327, 0.09612201716954163, -0.8348993318078036, 0.16510066819219657);
            var f1 = new Filter(1.0, 0.0, -1.0, -0.07171381225071657, 0.4593473763971199);
            var f2 = new Filter(1.0, -2.0, 1.0, -1.6741170562454972, 0.7779400098768485);

            for (int j = 0; j < length; j++) { int k = pass == 0 ? j : length - 1 - j; v[k] = f2.Tick(f1.Tick(f0.Tick(v[k]))); }
        }
        var env = new double[length / hop]; for (int j = 0; j < env.Length; j++) { double a = 0; for (int k = 0; k < hop; k++) { double t = v[j * hop + k]; a += t * t; } env[j] = Sqrt(a / hop); }
        return env;
    }
    struct Filter
    {
        double b0, b1, b2, a1, a2, z1, z2;
        public Filter(double hz, bool high)
        {
            double w = 2 * PI * hz / Rate, cs = Cos(w), al = Sin(w) / Sqrt(2), a = 1 + al;
            b0 = b2 = (1 + (high ? cs : -cs)) / (2 * a); b1 = (high ? -2 : 2) * b0; a1 = -2 * cs / a; a2 = (1 - al) / a;
        }
        public Filter(double b, double c, double d, double e, double f) { b0 = b; b1 = c; b2 = d; a1 = e; a2 = f; }
        public double Tick(double x) { double y = x * b0 + z1; z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y; return y; }
    }
    static double[] Env(byte[] x, int from, int length, bool bass, int hop)
    {
        var lo = new Filter(bass ? 40 : 2500, true); var hi = new Filter(bass ? 300 : 12000, false);
        var a = new double[length / hop]; double sum = 0;
        for (int i = -Min(from, 2400); i < a.Length * hop; i++)
        {
            double v = hi.Tick(lo.Tick(Sample(x, from + i))); if (i < 0) continue;
            sum += v * v;
            if ((i + 1) % hop == 0) { a[i / hop] = Sqrt(sum / hop); sum = 0; }
        }
        return a;
    }
    static int Lag(double[] a, double[] b, int center, int limit)
    {
        int edge = Max(0, limit - center), n = Min(a.Length - edge, b.Length - center - limit) - edge;
        if (n < 50) return 0;
        double best = -1; int lag = 0;
        for (int k = -limit; k <= limit; k++)
        {
            double xy = 0, xx = 0, yy = 0, s = 0, t = 0;
            for (int j = edge; j < edge + n; j++) { double u = a[j], v = b[j + center + k]; xy += u * v; xx += u * u; yy += v * v; s += u; t += v; }
            double score = (xy - s * t / n) / Sqrt(Max(1e-20, (xx - s * s / n) * (yy - t * t / n)));
            if (score > best) { best = score; lag = k; }
        }
        return best < .25 ? 0 : lag;
    }
    public static int Snap(byte[] data, int start, int radius = 720)
    {
        int from = Max(0, start - radius - 480), len = Min(data.Length / 8 - from, 2 * radius + 1440);
        if (len < 520) return start;
        var a = Env(data, from, len, true, 1); double best = 0; int hit = start;
        double sum = 0;
        for (int i = 0; i < 240; i++) sum += a[240 + i] - a[i];
        for (int i = 240; i < len - 240; i++)
        {
            if (Abs(from + i - start - 192) <= radius && sum > best) { best = sum; hit = from + i - 192; }
            sum += a[i + 240] + a[i - 240] - 2 * a[i];
        }
        return Max(0, hit);
    }
    public static Clip[] Align(Clip[] bank)
    {
        if (bank.Any(c => c == null)) throw new Exception("Capture all three loops to align them.");
        var output = bank.ToArray(); int len = bank.Min(c => c.End - c.Start);
        var a = Env(bank[0].Data, bank[0].Start, len, true, 12);
        for (int i = 1; i < 3; i++)
        {
            var c = bank[i]; int lag = 12 * Lag(a, Env(c.Data, c.Start, len, true, 12), 0, 100);
            int pos = Clamp(c.Start + lag, 0, c.Data.Length / 8 - (c.End - c.Start));
            output[i] = c with { Start = pos, End = pos + (c.End - c.Start) };
        }
        return output;
    }
    public static double Bpm(byte[] x, int start = 0, int end = -1)
    {
        if (end < 0) end = x.Length / 8;
        int len = end - start; double eight = 480.0 * Rate / len;
        if (eight >= 50 && eight <= 200) return Round(eight, 2);
        if (len < Rate * 2) return 120;
        len = Min(len, Rate * 120);
        var low = Env(x, start, len, true, 240); var high = Env(x, start, len, false, 240);
        int n = low.Length; var flux = new double[n];
        foreach (var band in new[] { low, high })
        {
            double scale = band.Average() + 1e-7;
            for (int i = 2; i < n; i++) flux[i] += Sqrt(Max(0, band[i] - band[i - 2]) / scale);
        }
        double[] corr = new double[1930]; double mean = flux.Average();
        for (int i = 0; i < n; i++) flux[i] -= mean;
        for (int lag = 45; lag < Min(n * 3 / 4, corr.Length); lag++)
        {
            double sum = 0; for (int i = lag; i < n; i++) sum += flux[i] * flux[i - lag];
            corr[lag] = sum / (n - lag);
        }
        double Score(double period)
        {
            double sum = 0; foreach (int m in new[] { 1, 2, 3, 4, 8 })
            {
                int j = (int)Round(period * m); double v = Max(corr[j], Max(corr[j - 1], corr[j + 1]));
                sum += v * (m == 4 ? 1.4 : m == 3 ? .5 : 1);
            }
            return sum * Exp(-1.4 * Pow(Log(period / 108), 2));
        }
        double period = Enumerable.Range(60, 181).MaxBy(p => Score(p));
        // Fit lag versus beat count, using longer baselines for fractional BPM.
        for (int pass = 0; pass < 2; pass++)
        {
            double xy = 0, xx = 0; for (int m = 1; m <= Min(16, (int)(Min(1900, n * .65) / period)); m++)
            {
                int center = (int)Round(m * period), width = pass == 0 ? 2 + m : 3;
                int j = Enumerable.Range(center - width, 2 * width + 1).MaxBy(j => corr[j]);
                if (corr[j] <= 0) continue;
                double delta = .5 * (corr[j - 1] - corr[j + 1]) / (corr[j - 1] + corr[j + 1] - 2 * corr[j] - 1e-20);
                double weight = corr[j] * corr[j]; xy += m * (j + Clamp(delta, -.5, .5)) * weight; xx += m * m * weight;
            }
            if (xx > 0) period = Clamp(xy / xx, 60, 240);
        }
        double bpm = 12000 / period; return Abs(bpm - Round(bpm)) < .075 ? Round(bpm) : Round(bpm, 2);
    }
    public static double Fit(byte[] data, int start, int end, double bpm)
    {
        double gap = Rate * 60 / bpm; var pts = new List<(int i, int t)>();
        for (int i = 0; i <= 256 && start + i * gap <= end + 1; i++)
        {
            int pos = (int)Round(start + i * gap); if (pos + 1200 >= data.Length / 8) break;
            int hit = Snap(data, pos, 1600); if (hit != pos || i == 0) pts.Add((i, hit));
        }
        if (pts.Count < 4) throw new Exception("Select at least four strong beats to refine tempo.");
        double avg = pts.Average(p => p.i); double slope = pts.Sum(p => (p.i - avg) * p.t) / pts.Sum(p => Pow(p.i - avg, 2));
        return Round(Clamp(60 * Rate / slope, 50, 200), 2);
    }
    public static byte[] Wave(byte[] raw) => Pack(raw, 1, 16);
    static byte[] Pack(byte[] raw, double gain, int bits)
    {
        int size = bits / 8, n = raw.Length / 4 * size;
        using var s = new MemoryStream(n + 44); using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(n + 36); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 2 * size); w.Write((short)(2 * size)); w.Write((short)bits); w.Write("data"u8); w.Write(n);
        int scale = 1 << (bits - 1);
        foreach (float v in MemoryMarshal.Cast<byte, float>(raw.AsSpan()))
        {
            int z = (int)Clamp(Round(v * gain * scale), -scale, scale - 1); w.Write((short)z); if (bits == 24) w.Write((byte)(z >> 16));
        }
        return s.ToArray();
    }
    public static byte[] Render(Clip c, int root, int frames, bool save = false) => Pack(ShiftRaw(c, root, frames, out _), 1, save ? 24 : 16);
    static byte[] ShiftRaw(Clip c, int root, int frames, out int delay)
    {
        if (c.End - c.Start != frames) throw new Exception("BPM changed. Recapture all three loops at this tempo.");
        if (frames < 480) throw new Exception("Select a longer clip.");
        var raw = c.Data[(8 * c.Start)..(8 * c.End)]; int diff = (root - c.Root + 18) % 12 - 6; delay = 0;
        if (diff != 0)
        {
            if (frames > Rate * 60) throw new Exception("Select at most 60 seconds to pitch shift.");
            var triple = new byte[raw.Length * 3]; for (int i = 0; i < 3; i++) raw.CopyTo(triple, i * raw.Length);
            var y = Run(triple, "-f", "f32le", "-ar", "48000", "-ac", "2", "-i", "pipe:0", "-af", FormattableString.Invariant($"rubberband=pitch={Pow(2, diff / 12.0):F8}:pitchq=quality:transients=crisp:formant=preserved:channels=together"));
            int pad = Min(3840, frames / 3); int n = Min(frames, Rate * 6);
            if (y.Length / 8 < 2 * frames + pad) throw new Exception("Incomplete pitch render.");
            int hop = 24;
            int coarse = Lag(Env(raw, 0, n, false, hop), Env(y, frames - pad, n + 2 * pad, false, hop), pad / hop, pad / hop) * hop;
            int window = Min(288, pad / 2 / 6 * 6);
            int fine = Lag(Attack(raw, 0, n, 6), Attack(y, frames + coarse - window, n + 2 * window, 6), window / 6, window / 6) * 6;
            delay = Clamp(coarse + fine, -pad, pad); raw = y[(8 * (frames + delay))..(8 * (2 * frames + delay))];
        }
        var samples = MemoryMarshal.Cast<byte, float>(raw.AsSpan()); for (int j = 0; j < 96; j++) for (int ch = 0; ch < 2; ch++)
            {
                samples[j * 2 + ch] *= j / 96f; samples[(frames - 1 - j) * 2 + ch] *= j / 96f;
            }
        return raw;
    }

    static (double rms, double peak, double lufs) CheckWave(string path, int frames)
    {
        var w = File.ReadAllBytes(path); if (w.Length != 44 + frames * 6 || BitConverter.ToInt32(w, 24) != Rate || BitConverter.ToInt16(w, 34) != 24 || BitConverter.ToInt16(w, 22) != 2) throw new Exception("Unexpected WAV format.");
        double peak = 0, sum = 0; var energy = new double[frames / 4800];
        for (int ch = 0; ch < 2; ch++)
        {
            var shelf = new Filter(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, .73248077421585);
            var hp = new Filter(1, -2, 1, -1.99004745483398, .99007225036621);
            for (int i = 0; i < frames; i++)
            {
                int j = 44 + i * 6 + ch * 3; double v = (w[j] + (w[j + 1] << 8) + ((sbyte)w[j + 2] << 16)) / 8388608.0;
                if ((i == 0 || i == frames - 1) && v != 0) throw new Exception("Nonzero loop edge.");
                sum += v * v; peak = Max(peak, Abs(v)); double u = hp.Tick(shelf.Tick(v)); if (i / 4800 < energy.Length) energy[i / 4800] += u * u / 4800;
            }
        }
        double rms = Sqrt(sum / (2 * frames)); if (rms < .00001 || peak > .89) throw new Exception("Export level outside safe range.");
        var blocks = Enumerable.Range(0, energy.Length - 3).Select(i => energy.Skip(i).Take(4).Average()).Where(e => e > 1.17247e-7).ToArray();
        double gate = blocks.DefaultIfEmpty().Average() * .1;
        return (rms, peak, -.691 + 10 * Log10(Max(1e-10, blocks.Where(e => e >= gate).DefaultIfEmpty().Average())));
    }
    public static string Export(Clip[] slots, double bpm, string name, string parent, Action<int> progress)
    {
        if (slots.Any(c => c == null)) throw new Exception("Capture all three slots first.");
        name = name.Trim(); if (name.Length == 0 || name.Length > 72 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || "._".Contains(name[0]) || name.EndsWith('.') || System.Text.RegularExpressions.Regex.IsMatch(name.Split('.')[0].Trim(), @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) throw new Exception("Choose a valid Windows folder name up to 72 characters.");
        string target = Path.Combine(parent, name); if (Directory.Exists(target) || File.Exists(target)) throw new Exception("Name already in use. Choose another.");
        Directory.CreateDirectory(parent); string tmp = Path.Combine(parent, "_studio" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp);
        try
        {
            string marker = Path.Combine(tmp, ".studio-pending"); File.WriteAllText(marker, Path.GetFileName(tmp)); int n = (int)Round(Rate * 480 / bpm); var bank = new List<(string file, byte[] data, double rms, int delay)>(); double level = .14;
            for (int i = 0; i < 21; i++)
            {
                int root = Roots[i / 3]; var raw = ShiftRaw(Fill(slots[i % 3], bpm), root, n, out int delay);
                double sum = 0, peak = 0; foreach (float v in MemoryMarshal.Cast<byte, float>(raw.AsSpan())) { sum += v * v; peak = Max(peak, Abs(v)); }
                double rms = Sqrt(sum / (n * 2)); if (!double.IsFinite(rms) || rms < .0001) throw new Exception("Silent or invalid loop.");
                level = Min(level, .88999 * rms / peak); bank.Add(($"{i + 1:D2}_{Names[root]}{Types[i % 3]}.wav", raw, rms, delay)); progress(i + 1);
            }
            var stats = new List<string> { "File, RMS dBFS, peak, integrated LUFS, measured lag ms" };
            var loud = new List<double>(); double peakMax = 0;
            foreach (var item in bank)
            {
                string path = Path.Combine(tmp, item.file); File.WriteAllBytes(path, Pack(item.data, level / item.rms, 24));
                var m = CheckWave(path, n); loud.Add(m.lufs); peakMax = Max(peakMax, m.peak);
                stats.Add(FormattableString.Invariant($"{item.file},{20 * Log10(m.rms):F2},{m.peak:F5},{m.lufs:F2},{item.delay / 48.0:F3}"));
            }
            if (Directory.GetFiles(tmp, "*.wav").Length != 21) throw new Exception("Incomplete export.");
            var cuts = slots.Select(c => new { beats = c.Beats, startSeconds = c.Start / (double)Rate, endSeconds = c.End / (double)Rate, root = Names[c.Root] });
            File.WriteAllText(Path.Combine(tmp, "rhythm.json"), JsonSerializer.Serialize(new { name, bpm, beats = 8, cuts, rmsDb = Round(20 * Log10(level), 2) }));
            File.WriteAllLines(Path.Combine(tmp, "Levels.csv"), stats); File.Delete(marker); Directory.Move(tmp, target);
            return $"21 verified • {20 * Log10(level):F1} dB RMS • {loud.Min():F1} to {loud.Max():F1} LUFS • peak {peakMax:F3} • max correction {bank.Max(v => Abs(v.delay)) / 48.0:F2} ms";
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
