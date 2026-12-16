using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Input;
using NAudio.Wave;
using static System.Math;
namespace ChordOrgan;
sealed class LoopPlayer : IWaveProvider
{
    readonly byte[] wav;
    int cursor = 44;
    public WaveFormat WaveFormat { get; } = new WaveFormat(48000, 16, 2);
    public LoopPlayer(byte[] bytes) { if (bytes.Length <= 44) throw new InvalidDataException(); wav = bytes; }
    public int Read(byte[] buffer, int offset, int count)
    {
        int remaining = count;
        while (remaining > 0)
        {
            int take = Min(remaining, wav.Length - cursor);
            Buffer.BlockCopy(wav, cursor, buffer, offset, take);
            cursor += take; offset += take; remaining -= take; if (cursor == wav.Length) cursor = 44;
        }
        return count;
    }
}
partial class Desk
{
    ComboBox lengthBox = new(), focusBox = new();
    TextBlock warning;
    int Beats => lengthBox.SelectedIndex switch { 0 => 2, 1 => 4, _ => 8 };
    int cropFrames => Audio.Length(BPM, Beats);
    int edge, baseStart, baseEnd;
    double pressX;
    int analysisId;
    bool restoring;
    WasapiOut? output; ProgressBar? meter; int bankLength;
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(22) };
    readonly Rectangle head = new() { Width = 2, Height = 164, Fill = Ink(255, 241, 203), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    int playStart, playLength;
    void Stop()
    {
        pulse.Stop(); if (meter != null) meter.Value = 0; head.Visibility = Visibility.Collapsed;
        var old = output; output = null;
        if (old != null) { try { old.Stop(); } finally { old.Dispose(); } }
    }
    void Play(byte[] bytes, Clip? slot = null)
    {
        Stop();
        try
        {
            output = new WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared,true,40);
            output.Init(new LoopPlayer(bytes)); bankLength = (bytes.Length - 44) / 4; playStart = slot?.Start ?? start; playLength = slot == null ? (bytes.Length - 44) / 4 : slot.End - slot.Start;
            output.Play(); pulse.Start(); status.Text = "Looping   •   Choose Stop to finish";
        }
        catch { Stop(); throw new Exception("Playback failed. Check your Windows audio output."); }
    }
    void Tick()
    {
        if (output == null || playLength < 1 || span < 1) return;
        try
        {
            long heard = (long)(output.GetPosition()*48000.0/output.OutputWaveFormat.AverageBytesPerSecond);
            if (meter != null) { meter.Value = 100.0 * (heard % bankLength) / bankLength; head.Visibility = Visibility.Collapsed; return; }
            long pos = playStart + heard % playLength;
            head.Visibility = pos >= offset && pos < offset + span ? Visibility.Visible : Visibility.Collapsed;
            Canvas.SetLeft(head, (pos - offset) * wave.ActualWidth / span);
        }
        catch { Stop(); status.Text = "Playback device unavailable."; }
    }
    void Handles(double w)
    {
        foreach (int side in new[] { 1, 2 })
        {
            int n = side == 1 ? start : end;
            if (n < offset || n > offset + span) continue;
            double x = (n - offset) * w / span;
            var tab = new Border
            {
                Background = brass,
                CornerRadius = new CornerRadius(4),
                Width = 24,
                Height = 28,
                IsHitTestVisible = false,
                Child = new TextBlock { Text = side == 1 ? "S" : "E", Foreground = dark, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Canvas.SetTop(tab, side == 1 ? 2 : 134); Canvas.SetLeft(tab, Clamp(x - 12, 0, Max(0, w - 24))); wave.Children.Add(tab);
        }
        wave.Children.Add(head);
    }
    int Hit(double x, double y)
    {
        double w = wave.ActualWidth, left = (start - offset) * w / span, right = (end - offset) * w / span;
        double dl = left < 0 || left > w ? double.PositiveInfinity : Abs(left - x);
        double dr = right < 0 || right > w ? double.PositiveInfinity : Abs(right - x);
        if (y < 32 && dl <= 24) return 1;
        if (y > 132 && dr <= 24) return 2;
        if (Min(dl, dr) > 10) return 0;
        return dl < dr ? 1 : 2;
    }
    void DragEdge(int pos)
    {
        if (edge == 1) { start = Clamp(pos, 0, baseEnd - 1); end = baseEnd; }
        else if (edge == 2) { start = baseStart; end = Clamp(pos, baseStart + 1, data.Length / 8); }
        else { start = Min(anchor, pos); end = Max(anchor, pos); }
    }
    void Begin(PointerRoutedEventArgs e)
    {
        if (data == null || busy || drag) return; Stop();
        var pt = e.GetCurrentPoint(wave).Position; pressX = pt.X; anchor = At(e); baseStart = start; baseEnd = end;
        edge = Hit(pt.X, pt.Y); focusBox.SelectedIndex = edge; drag = wave.CapturePointer(e.Pointer); e.Handled = true;
    }
    void Move(PointerRoutedEventArgs e, bool finish)
    {
        if (!drag) return;
        int v = At(e); bool click = Abs(e.GetCurrentPoint(wave).Position.X - pressX) < 3;
        if (edge != 0) v = (edge == 1 ? baseStart : baseEnd) + (v - anchor);
        if (!finish) { if (!click) { DragEdge(v); Draw(); } return; }
        drag = false; wave.ReleasePointerCapture(e.Pointer);
        if (click && edge == 0) { Cut(autoSnap.IsChecked == true ? Audio.Snap(data, anchor) : anchor); return; }
        if (click) { start = baseStart; end = baseEnd; Draw(); return; }
        DragEdge(v); Guess();
    }
    void Step(int by)
    {
        if (data == null) return; Stop(); baseStart = start; baseEnd = end; edge = focusBox.SelectedIndex;
        if (edge == 0) { Nudge(by); Analyze(); }
        else { DragEdge((edge == 1 ? start : end) + by); dirty = true; estimate.Text = "Manual crop"; Draw(); Analyze(); }
    }
    void ZoomAt(double factor)
    {
        if (data == null) return;
        int point = focusBox.SelectedIndex switch { 1 => start, 2 => end, _ => (start + end) / 2 };
        span = Clamp((int)Min(data.Length / 8, Round(span * factor)), Min(480, data.Length / 8), data.Length / 8);
        offset = Clamp(point - span / 2, 0, data.Length / 8 - span); Draw();
    }

    async void Analyze()
    {
        int id = ++analysisId;
        if (data == null || end <= start) { warning.Text = ""; return; }
        var c = new Clip(data, start, end, 0, file); double bpm = BPM; warning.Text = "Checking chord changes…";
        try
        {
            await Task.Delay(180); if (id != analysisId) return;
            var message = await Task.Run(() => Audio.Changes(c, bpm)); if (id != analysisId) return;
            warning.Text = message.Length > 0 ? message : "Listen before capture. Chord detection is an estimate.";
        }
        catch { if (id == analysisId) warning.Text = "Check the chord by ear."; }
    }
    async Task ConfirmCapture()
    {
        Stop(); Selection();
        if (end - start != cropFrames)
        {
            if (start + cropFrames > data.Length / 8) throw new Exception("Not enough audio. Choose a shorter length or an earlier start.");
            var d = Dialog("Resize this crop?", $"Capture uses {Beats} beats from the start ({cropFrames / 48000.0:F3} s). Your current end is different. Save WAV keeps the exact manual crop.");
            d.PrimaryButtonText = "Resize and review";
            if (await d.ShowAsync() == ContentDialogResult.Primary) { end = start + cropFrames; Guess(); status.Text = "Review the resized selection, then capture."; }
            return;
        }
        var c = Selection(); double bpm = BPM;
        string msg = await Task.Run(() => Audio.Changes(c, bpm));
        if (msg.Length > 0) { var d = Dialog("Check this crop", msg); d.PrimaryButtonText = "Capture anyway"; if (await d.ShowAsync() != ContentDialogResult.Primary) return; }
        Capture();
    }
}

