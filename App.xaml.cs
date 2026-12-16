using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using System.Runtime.InteropServices;
using static System.Math;
using Path = System.IO.Path;
using Brush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using C = Microsoft.UI.ColorHelper;
namespace ChordOrgan;
public partial class App : Application
{
    Window window;
    public App() { InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { var studio = new Desk(); window = studio; if (Environment.GetCommandLineArgs().Contains("--smoke")) { studio.Smoke(); return; } window.Activate(); }
        catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "Studio-startup.txt"), e.ToString()); Exit(); }
    }
}
partial class Desk : Window
{
    static Brush Ink(byte r, byte g, byte b) => new(C.FromArgb(255, r, g, b));
    Brush brass = Ink(241, 190, 114), mint = Ink(116, 224, 191), dark = Ink(17, 29, 31);
    StackPanel page = new() { Spacing = 8, Padding = new Thickness(22), MinWidth = 950 };
    StackPanel row;
    TextBlock status, source, readout, estimate;
    Canvas wave = new() { Height = 164 };
    NumberBox tempo = new() { Minimum = 50, Maximum = 200, Value = 120, SmallChange = .1, Width = 122, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
    ComboBox key = new(), kind = new(), target = new();
    TextBox title = new() { Text = "My Groove", Width = 225 }, feel = new() { Text = "1971 funk, warm bass and drums", Width = 262 };
    Button[] slots = new Button[3]; Clip[] bank = new Clip[3];
    byte[] data; string file = ""; int start, end, offset, span, anchor; bool busy, drag;
    double BPM => double.IsFinite(tempo.Value) ? Round(tempo.Value, 2) : 120;
    int frames => (int)Round(48000 * 480 / BPM);
    void Row() { row = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center }; page.Children.Add(row); }
    T Add<T>(T c) where T : FrameworkElement { c.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(c); return c; }
    TextBlock Label(string t, int size = 14, Brush color = null) => Add(new TextBlock { Text = t, FontSize = size, Foreground = color ?? brass, TextTrimming = TextTrimming.CharacterEllipsis });
    Button Btn(string s, Func<Task> fn, bool highlight = false)
    {
        var b = Add(new Button { Content = s, Padding = new Thickness(13, 9, 13, 9), CornerRadius = new CornerRadius(6) });
        if (highlight) { b.Background = brass; b.Foreground = dark; }
        b.Click += async (_, _) => await Safe(fn); return b;
    }
    Button Act(string s, Action a) => Btn(s, () => { a(); return Task.CompletedTask; });
    async Task Safe(Func<Task> action)
    {
        if (busy) return; busy = true; page.IsHitTestVisible = false;
        try { await action(); }
        catch (Exception e) { status.Text = e.GetBaseException().Message; status.Foreground = brass; }
        finally { page.IsHitTestVisible = true; busy = false; }
    }
    void Combo(ComboBox c, string[] items, int width) { c.Width = width; foreach (var t in items) c.Items.Add(t); c.SelectedIndex = 0; Add(c); }
    IntPtr Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);
    async Task<string> Pick(bool project)
    {
        var picker = new FileOpenPicker(); WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        foreach (var ext in (project ? ".cssproj" : ".wav .mp3 .flac .ogg .m4a").Split(' ')) picker.FileTypeFilter.Add(ext);
        return (await picker.PickSingleFileAsync())?.Path;
    }
    async Task<string> Save(string ext, string name)
    {
        var picker = new FileSavePicker { SuggestedFileName = name }; WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        picker.FileTypeChoices.Add("Sample Studio " + ext, new List<string> { ext }); return (await picker.PickSaveFileAsync())?.Path;
    }
    static readonly (string Name,int Tempo,string Style)[] examples={
        ("Porch funk",104,"Lo-fi Optigan 1971 funk, muted wah guitar, dry drums, round bass, mono disc hiss and flutter"),
        ("Bossa lounge",128,"Lo-fi Optigan bossa nova, nylon guitar, brushed snare, soft bass, mono disc hiss and flutter"),
        ("Kingston ska",116,"Lo-fi Optigan early ska, offbeat piano, upright bass, rim clicks, mono disc hiss and flutter"),
        ("Sunday soul",88,"Lo-fi Optigan slow soul, tremolo organ, soft kick, tambourine, mono disc hiss and flutter"),
        ("Space lounge",98,"Lo-fi Optigan space lounge, woozy strings, muted bass, bongos, mono disc hiss and flutter"),
        ("Disco dust",120,"Lo-fi Optigan 1976 disco, choppy guitar, four-on-floor, hi-hat, mono disc hiss and flutter")
    };
    static string Prompt(string style,double bpm)=>FormattableString.Invariant($"{style.Trim().TrimEnd('.')}. {bpm:0.##} BPM, steady 4/4 instrumental. 4 bars C major, 4 bars Cm, 4 bars C7. Play twice. No fills or lead.");
    public Desk()
    {
        Title = "Chord Organ Sample Studio   /   0.5"; AppWindow.Resize(new Windows.Graphics.SizeInt32(1110, 915));
        var scroll = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Ink(39, 30, 27) };
        Content = scroll; scroll.AllowDrop = true;
        scroll.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy; };
        scroll.Drop += async (_, e) => await Safe(async () => { if ((await e.DataView.GetStorageItemsAsync()).FirstOrDefault() is StorageFile f) await Open(f.Path); });
        Row(); Label("SAMPLE STUDIO", 26).Width = 265;
        Btn("Open audio", async () => await Open(await Pick(false)), true); Btn("Open project", async () => await Open(await Pick(true))); Btn("Save project", SaveSession); Btn("Instructions   F1", Help); Btn("Reset", async () => { var d = Dialog("Clear all slots?", "Save your project first to keep any unsaved changes."); d.PrimaryButtonText = "Clear"; if (await d.ShowAsync() == ContentDialogResult.Primary) Reset(); });
        var f1 = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F1 }; f1.Invoked += async (_, e) => { e.Handled = true; await Safe(Help); }; page.KeyboardAccelerators.Add(f1);
        Row(); Label("01    SUNO GUIDE",15,mint);
        var choices=new ComboBox{Width=166,PlaceholderText="Optigan styles"};
        foreach(var preset in examples)choices.Items.Add(preset.Name);
        Add(choices);feel.Width=221;Add(feel);Label("BPM");Add(tempo);
        Act("Copy prompt",()=>{var d=new DataPackage();d.SetText(Prompt(feel.Text,BPM));Clipboard.SetContent(d);Clipboard.Flush();status.Text="Prompt copied. Paste it into Suno, then open the resulting WAV here.";});
        Btn("Save MIDI guide",async()=>{var path=await Save(".mid","Chord guide");if(path!=null)File.WriteAllBytes(path,Midi.Make(BPM));});
        Row();var count=Label("",13,mint);count.Width=84;
        var previewText=Label("",14,Ink(235,226,207));previewText.Width=860;previewText.TextWrapping=TextWrapping.Wrap;previewText.IsTextSelectionEnabled=true;
        bool choosing=false;
        void ShowPrompt(){string text=Prompt(feel.Text,BPM);previewText.Text=text;count.Text=$"{text.Length} chars";count.Foreground=text.Length>=200?brass:mint;}
        choices.SelectionChanged+=(_,_)=>{if(choices.SelectedIndex<0)return;var selected=examples[choices.SelectedIndex];choosing=true;feel.Text=selected.Style;if(data==null)tempo.Value=selected.Tempo;choosing=false;ShowPrompt();};
        feel.TextChanged+=(_,_)=>{if(!choosing&&choices.SelectedIndex>=0&&feel.Text!=examples[choices.SelectedIndex].Style)choices.SelectedIndex=-1;ShowPrompt();};
        tempo.ValueChanged+=(_,_)=>ShowPrompt();
        feel.Text=examples[0].Style;tempo.Value=examples[0].Tempo;choices.SelectedIndex=0;ShowPrompt();
        Row();Label("Make a Suno instrumental or record your own. Hold C, Cm and C7 for four bars each. Use audio you own or have permission to sample.",14).Width=980;
        Row(); source = Label("02    AUDIO    /    Drop your Suno WAV or recording here", 15, mint); source.Width = 530;
        Act("Zoom −", () => Zoom(2)); Act("Zoom +", () => Zoom(.5)); Act("Fit", () => Zoom(100000)); Act("◀", () => Pan(-1)); Act("▶", () => Pan(1));
        wave.Background = dark; page.Children.Add(wave); wave.SizeChanged += (_, _) => Draw();
        pulse.Tick += (_, _) => Tick();
        wave.PointerPressed += (_, e) => Pointer(() => Begin(e));
        wave.PointerMoved += (_, e) => Pointer(() => Move(e, false));
        wave.PointerReleased += (_, e) => Pointer(() => Move(e, true));
        wave.PointerCaptureLost += (_, _) => { if (drag) { drag = false; start = baseStart; end = baseEnd; Draw(); } };
        Row(); Label("CROP"); Combo(lengthBox, new[] { "2 beats", "4 beats", "8 beats" }, 115); lengthBox.SelectedIndex = 2;
        lengthBox.SelectionChanged += (_, _) => { if (restoring) return; Stop(); UpdateTime(); if (data != null) Cut(start); };
        Act("Set length", () => Cut(start)); Act("Snap onset", Snap); Label("NUDGE"); Combo(focusBox, new[] { "Whole", "Start", "End" }, 105);
        Act("−10 ms", () => Step(-480)); Act("−1 ms", () => Step(-48)); Act("+1 ms", () => Step(48)); Act("+10 ms", () => Step(480));
        Row(); readout = Label("Click a downbeat or drag a range"); readout.Width = 370; estimate = Label("", 14, mint); estimate.Width = 185;
        Act("Zoom to crop", () => { if (data != null) { focusBox.SelectedIndex = 0; ZoomAt(1.16 * (end - start) / span); } });
        Act("Fine −", () => ZoomAt(1.2)); Act("Fine +", () => ZoomAt(1 / 1.2));
        Row(); warning = Label("Drag S or E to trim one side. Choose 2, 4 or 8 beats for capture.", 14, brass); warning.Width = 935;
        Row(); Label("TEMPO"); Act("×1.5", () => Adjust(1.5)); Act("×⅔", () => Adjust(2.0 / 3)); Act("×2", () => Adjust(2)); Act("½", () => Adjust(.5));
        Act("Refine BPM", () => { Selection(); tempo.Value = Audio.Fit(data, start, end, BPM); status.Text = "Refined from nearby onsets. Check the eight-beat length before capture."; });
        duration = Label("", 14, mint); Add(autoSnap); Act("Align slots", AlignSlots); Act("Undo align", () => { if (undo != null) { bank = undo; undo = null; Refresh(); dirty = true; status.Text = "Alignment undone"; } });
        Row(); strength = Label("Chord evidence appears after selecting a passage", 13, mint);
        tempo.ValueChanged += (_, _) => { if (data != null) { dirty = true; Analyze(); } UpdateTime(); }; UpdateTime(); Row(); Label("Source root"); Combo(key, Audio.Names, 78); Combo(kind, new[] { "Major", "Minor", "Dominant 7" }, 145); Label("Shift to"); Combo(target, Audio.Names, 78);
        Act("Play crop", () => { var c = Selection(); Play(Audio.Wave(c.Data[(8 * c.Start)..(8 * c.End)])); });
        Btn("Play shifted", async () => Play(await Shift())); Act("Stop", () => { Stop(); status.Text = "Stopped"; });
        Row(); Label("03    CAPTURE    /    Confirm the chord and listen before capturing", 15, mint).Width = 633;
        Btn("Capture loop", ConfirmCapture, true); Btn("Save WAV", async () => { var path = await Save(".wav", "Shifted loop"); if (path != null) { File.WriteAllBytes(path, await Shift(true)); status.Text = "WAV saved"; } });
        Row(); for (int i = 0; i < 3; i++) { int j = i; slots[i] = Act("", () => Recall(j)); slots[i].Width = 300; }
        Refresh();
        Row(); Label("04    PRESET", 15, mint); Add(title); Btn("Preview bank", Preview); Btn("Export 21 chords", Export, true);
        Row(); status = Label("F1 for a walkthrough    /    WAV, MP3, FLAC, M4A and OGG", 15, mint); status.Width = 915; status.TextWrapping = TextWrapping.Wrap;
        foreach (var c in new[] { key, kind, target }) c.SelectionChanged += (_, _) => { if (data != null) dirty = true; };
        foreach (var t in new[] { title, feel }) t.TextChanged += (_, _) => { if (data != null) dirty = true; };
        AppWindow.Closing += (_, e) =>
        {
            if (allowClose) return;
            if (busy) { e.Cancel = true; status.Text = "Finish the current operation before closing."; return; }
            if (!dirty) return;
            e.Cancel = true;
            DispatcherQueue.TryEnqueue(async () => await Safe(async () => { if (await CanLeave()) { allowClose = true; DispatcherQueue.TryEnqueue(() => Close()); } }));
        };
        Closed += (_, _) => Stop();
        _ = CheckTools();
    }
    int At(PointerRoutedEventArgs e) => Clamp(offset + (int)(span * Clamp(e.GetCurrentPoint(wave).Position.X / wave.ActualWidth, 0, 1)), 0, data.Length / 8);
    void Zoom(double factor) => ZoomAt(factor);
    void Pan(int dir) { if (data == null) return; offset = Clamp(offset + dir * span / 2, 0, data.Length / 8 - span); Draw(); }
    void Draw()
    {
        wave.Children.Clear(); double w = wave.ActualWidth; if (data == null || w < 2 || span == 0) return;
        double X(int n) => Clamp(w * (n - offset) / span, 0, w);
        void Rect(double x, double width, Brush b) { if (width <= 0) return; var r = new Rectangle { Fill = b, Width = width, Height = 164, IsHitTestVisible = false }; Canvas.SetLeft(r, x); wave.Children.Add(r); }
        Rect(X(start), X(end) - X(start), Ink(30, 75, 67));
        for (int i = 0; i <= Beats; i++) { int n = start + (int)Round(i * frames / 8.0); if (n >= offset && n < offset + span) Rect(X(n), 1, Ink(66, 105, 96)); }
        var shape = new Polyline { Stroke = mint, StrokeThickness = 1.1, IsHitTestVisible = false }; double step = span / w;
        for (int x = 0; x < (int)w; x++) { int peak = 0; for (int k = (int)(x * step); k < (int)((x + 1) * step); k += Max(1, (int)step / 80)) peak = Max(peak, (int)(32768 * Min(1, Abs(BitConverter.ToSingle(data, 8 * (offset + k)))))); double h = Max(.6, peak / 410.0); shape.Points.Add(new Windows.Foundation.Point(x, 82 - h)); shape.Points.Add(new Windows.Foundation.Point(x, 82 + h)); }
        wave.Children.Add(shape); foreach (var n in new[] { start, end }) if (n >= offset && n <= offset + span) Rect(X(n), 2, brass);
        Handles(w); readout.Text = $"{start / 48000.0:F3} – {end / 48000.0:F3} s    /    {(end - start) / 48000.0:F3} s    /    {(data.Length / 8.0) / span:F1}×";
    }
    void Guess()
    {
        dirty = true; Analyze();
        var q = Audio.Detect(data, start, end); strength.Text = q.root < 0 ? q.strength : "Relative pitch strength    /    " + q.strength + "     •     Compare major third, minor third and flat seventh by ear.";
        if (q.root < 0) { estimate.Text = "Uncertain"; Draw(); return; }
        key.SelectedIndex = target.SelectedIndex = q.root; kind.SelectedIndex = q.kind; estimate.Text = "Estimate   " + Audio.Names[q.root] + Audio.Types[q.kind]; Draw();
    }
    void Cut(int pos) { if (data == null) return; start = Clamp(pos, 0, Max(0, data.Length / 8 - cropFrames)); end = Min(data.Length / 8, start + cropFrames); Guess(); }
    void Nudge(int n) { if (data == null) return; n = Clamp(n, -start, data.Length / 8 - end); start += n; end += n; dirty = true; Draw(); }
    Clip[] undo;
    bool dirty, allowClose;
    CheckBox autoSnap = new() { Content = "Auto snap" };
    TextBlock strength, duration;
    void Snap() { if (data != null) Cut(Audio.Snap(data, start)); }
    void AlignSlots()
    {
        var old = bank;
        bank = Audio.Align(old); undo = old; dirty = true; Refresh();
        status.Text = "Start adjustments (ms)   " + string.Join("    ", bank.Select((c, i) => $"{(c.Start - old[i].Start) / 48.0:+0.00;-0.00;0.00}")) + "    /    Click a slot to review or Undo align.";
    }
    void Adjust(double ratio) { double value = Round(BPM * ratio, 2); if (value < 50 || value > 200) throw new Exception("Tempo must be 50–200 BPM."); tempo.Value = value; }
    void UpdateTime() { duration.Text = $"{Beats} beats = {60 * Beats / BPM:F3} s"; Draw(); }
    async Task<bool> CanLeave()
    {
        if (!dirty) return true;
        var dialog = Dialog("Save your project?", "The current edits have not been saved.");
        dialog.PrimaryButtonText = "Save project"; dialog.SecondaryButtonText = "Discard"; dialog.CloseButtonText = "Cancel";
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary) { await SaveSession(); return !dirty; }
        return result == ContentDialogResult.Secondary;
    }
    void Pointer(Action a) { try { a(); } catch (Exception e) { drag = false; wave.ReleasePointerCaptures(); status.Text = e.Message; } }
    async Task CheckTools()
    {
        var warning = await Task.Run(() =>
        {
            try { Audio.CleanStaging(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Chord Organ Rhythms")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return Audio.Check();
        });
        if (warning.Length > 0) status.Text = warning;
    }
    Clip Selection(bool exact = false)
    {
        if (data == null || end <= start) throw new Exception("Open audio first.");
        int stop = exact ? start + cropFrames : end; if (stop > data.Length / 8) throw new Exception("Not enough audio for the selected beats. Select an earlier start or check BPM.");
        return new Clip(data, start, stop, key.SelectedIndex, file, Beats);
    }
    async Task<byte[]> Shift(bool save = false) { int to = target.SelectedIndex; var c = Selection(); return await Task.Run(() => Audio.Render(c, to, c.End - c.Start, save)); }
    void Capture() { var c = Selection(true); end = c.End; undo = null; dirty = true; bank[kind.SelectedIndex] = c; Refresh(); Draw(); status.Text = $"Captured {Beats} beats. Bank playback repeats this {8 / Beats}× for eight beats."; }
    void Refresh() { for (int i = 0; i < 3; i++) { var c = bank[i]; slots[i].Content = new[] { "Major", "Minor", "Dominant 7" }[i] + (c == null ? "    /    empty" : $"    /    {Audio.Names[c.Root]}{Audio.Types[i]}    •    {c.Beats} beats  /  {c.Start / 48000.0:F2} s"); } }
    void ShowClip(Clip c, int k) { if (c == null) return; Stop(); restoring = true; lengthBox.SelectedIndex = c.Beats == 2 ? 0 : c.Beats == 4 ? 1 : 2; restoring = false; UpdateTime(); data = c.Data; file = c.Source; start = c.Start; end = c.End; offset = 0; span = data.Length / 8; source.Text = file; key.SelectedIndex = target.SelectedIndex = c.Root; kind.SelectedIndex = k; estimate.Text = "Saved selection"; Draw(); Analyze(); }
    void Recall(int i) { kind.SelectedIndex = i; ShowClip(bank[i], i); strength.Text = "Saved chord • Choose Set length to recalculate the estimate."; if (data != null) dirty = true; }
    void Reset() { Stop(); dirty = false; undo = null; strength.Text = ""; data = null; Analyze(); bank = new Clip[3]; Refresh(); Draw(); source.Text = "02    AUDIO    /    Drop your Suno WAV or recording here"; estimate.Text = readout.Text = ""; status.Text = "Cleared in-memory selections"; }
    async Task Open(string path)
    {
        if (path == null) return; Stop(); status.Text = "Opening…";
        if (path.EndsWith(".cssproj", StringComparison.OrdinalIgnoreCase))
        {
            if (!await CanLeave()) return; var (p, c) = await Task.Run(() => Project.Load(path)); Reset(); bank = c.Take(3).ToArray(); tempo.Value = p.Tempo; title.Text = p.Name; feel.Text = p.Feel; ShowClip(c[3], p.Kind); target.SelectedIndex = p.Target; Refresh(); dirty = false; status.Text = "Project restored"; return;
        }
        if (dirty && data != null && !bank.Any(c => c != null && c.Data == data && c.Start == start && c.End == end) && !await CanLeave()) return;
        var result = await Task.Run(() => { var x = Audio.Read(path); if (x.Length < 192000) throw new Exception("Choose at least half a second of audio."); return (x, Audio.Bpm(x), Audio.Detect(x, 0, x.Length / 8).key); });
        data = result.x; file = Path.GetFileName(path); span = data.Length / 8; offset = 0; source.Text = $"{file}   /   {span / 48000.0:F1} s   /   Key estimate  {result.key}";
        if (bank.All(c => c == null)) tempo.Value = result.Item2; Cut(0); status.Text = (span >= 48000 * 600 ? "Only the first 10 minutes loaded. " : "") + $"BPM estimate {result.Item2}   •   Confirm the chord and tempo by ear. Existing captures stay in place.";
    }
    async Task SaveSession()
    {
        var c = Selection(); var path = await Save(".cssproj", "Studio project"); if (path == null) return;
        var clips = bank.Append(c).ToArray(); var t = title.Text; var f = feel.Text; double b = BPM; int k = kind.SelectedIndex, j = target.SelectedIndex;
        await Task.Run(() => Project.Save(path, t, b, k, j, clips, f)); dirty = false; status.Text = "Project saved with embedded audio";
    }
    async Task Export()
    {
        Stop(); var name = title.Text.Trim(); var parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Chord Organ Rhythms"); double b = BPM; var q = DispatcherQueue;
        status.Text = "Building bank…"; var summary = await Task.Run(() => Audio.Export(bank, b, name, parent, i => q.TryEnqueue(() => status.Text = $"Rendering   {i} / 21")));
        status.Text = summary + "   /   Saved " + name + "   •   Select Rescan rhythms in Chord Organ.";
    }
    ContentDialog Dialog(string name, object content) => new() { XamlRoot = page.XamlRoot, Title = name, Content = content, CloseButtonText = "Back to Studio", RequestedTheme = ElementTheme.Dark };
    async Task Preview()
    {
        Stop(); var box = new StackPanel { Spacing = 6 }; var note = new TextBlock { Text = "Pick a chord to loop" }; box.Children.Add(note); meter = new ProgressBar { Minimum = 0, Maximum = 100, Width = 430 }; box.Children.Add(meter); int generation = 0;
        for (int i = 0; i < 3; i++)
        {
            var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 }; box.Children.Add(r);
            foreach (int root in Audio.Roots)
            {
                var c = bank[i]; var btn = new Button { Content = Audio.Names[root] + Audio.Types[i], Width = 60, Padding = new Thickness(2), IsEnabled = c != null }; r.Children.Add(btn);
                btn.Click += async (_, _) => { int g = ++generation; try { note.Text = "Rendering…"; int n = frames; double bpm = BPM; var bytes = await Task.Run(() => Audio.Render(Audio.Fill(c, bpm), root, n)); if (g == generation) { Play(bytes, c); note.Text = "Looping " + btn.Content; } } catch (Exception e) { note.Text = e.Message; } };
            }
        }
        var stop = new Button { Content = "Stop" }; stop.Click += (_, _) => { generation++; Stop(); note.Text = "Stopped"; }; box.Children.Add(stop);
        await Dialog("Audition bank", box).ShowAsync(); generation++; Stop(); meter = null; status.Text = "Ready";
    }
    async Task Help()
    {
        Stop(); using var reader = new StreamReader(typeof(Desk).Assembly.GetManifestResourceStream("Guide")); var sections = reader.ReadToEnd().Replace("\r", "").Split("# ", StringSplitOptions.RemoveEmptyEntries);
        var box = new StackPanel { Spacing = 14 }; var list = new ComboBox { Width = 370 }; var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15 }; foreach (var section in sections) list.Items.Add(section.Split('\n')[0]);
        list.SelectionChanged += (_, _) => { var part = sections[list.SelectedIndex]; text.Text = part[(part.IndexOf('\n') + 1)..].Trim(); }; list.SelectedIndex = 0; box.Children.Add(list); box.Children.Add(new ScrollViewer { Content = text, Height = 310 }); await Dialog("Instructions", box).ShowAsync();
    }
    public async void Smoke()
    {
        try
        {
            string[] args = Environment.GetCommandLineArgs(); var dir = args[2]; if (Audio.Check() != "") throw new Exception("FFmpeg check");
            for (int i = 0; i < 3; i++) { await Open(Directory.GetFiles(dir, $"0{i + 1}_*.wav")[0]); key.SelectedIndex = 0; kind.SelectedIndex = i; Capture(); }
            AlignSlots(); if (undo == null) throw new Exception("align"); bank = undo; undo = null; page.Measure(new Windows.Foundation.Size(1060, 800)); page.Arrange(new Windows.Foundation.Rect(0, 0, 1060, 800)); Zoom(.5); Pan(1); Recall(1); Draw();
            if (wave.Children.Count < 3 || bank.Any(c => c == null)) throw new Exception("wave or capture failed");
            using var guideReader = new StreamReader(typeof(Desk).Assembly.GetManifestResourceStream("Guide")!);
            var topics = guideReader.ReadToEnd().Split("# ",StringSplitOptions.RemoveEmptyEntries);
            if(!topics[0].StartsWith("Start here") || !topics[1].StartsWith("Suno guide") || !topics[2].StartsWith("Record your own") || !topics.Last().StartsWith("Using another song")) throw new Exception("Incorrect guide order");
            foreach(var item in examples){var prompt=Prompt(item.Style,item.Tempo);if(prompt.Length>=200||!prompt.Contains("Optigan")||!prompt.Contains("4 bars C7"))throw new Exception(prompt.Length+" "+prompt);}
            var guideRow=(StackPanel)feel.Parent;double required=guideRow.Children.Cast<FrameworkElement>().Sum(e=>e.ActualWidth)+(guideRow.Children.Count-1)*guideRow.Spacing;
            if(page.Children[1]!=feel.Parent || tempo.Parent!=feel.Parent || required>1016 || required<1) throw new Exception("Guide row layout "+required);
            if(Midi.Make(BPM).Length<100)throw new Exception("MIDI guide");
            
            int savedStart = start, savedEnd = end; baseStart = start; baseEnd = end; edge = 1; DragEdge(start + 48);
            if (end != savedEnd || start != savedStart + 48) throw new Exception("Start edge"); baseStart = start; edge = 2; DragEdge(end - 48);
            if (start != savedStart + 48 || end != savedEnd - 48) throw new Exception("End edge");
            Recall(1); lengthBox.SelectedIndex = 1; kind.SelectedIndex = 1; Capture(); if (bank[1].Beats != 4) throw new Exception("Four beats");
            Recall(2); lengthBox.SelectedIndex = 0; kind.SelectedIndex = 2; Capture(); if (bank[2].Beats != 2) throw new Exception("Two beats"); Recall(1);
            if (args.Contains("--clock"))
            {
                Zoom(100000); Play(Audio.Wave(new byte[48000 * 8])); await Task.Delay(240); Tick();
                double x1 = Canvas.GetLeft(head); await Task.Delay(170); Tick(); double x2 = Canvas.GetLeft(head);
                if (head.Visibility != Visibility.Visible || x2 <= x1) throw new Exception($"Clock failure {x1} {x2}"); Stop();Play(Audio.Wave(new byte[48000*8]));await Task.Delay(120);Tick();Stop();
            }
            if(args.Length>5){var previous=Project.Load(args[5]);if(previous.clips[0]==null)throw new Exception("Legacy project");}
            var test = args[3] + ".cssproj"; Project.Save(test, "Roundtrip", BPM, 1, 4, bank.Append(Selection()).ToArray(), feel.Text); Reset(); await Open(test);
            if (bank[2]?.Beats != 2 || bank[1]?.Beats != 4 || Beats != 4 || target.SelectedIndex != 4 || kind.SelectedIndex != 1) throw new Exception("Project UI failure");
            File.WriteAllText(args[3], "guide and MIDI OK, row width "+required+" / project " + wave.ActualWidth + " " + BPM + " " + slots[2].Content);
        }
        catch (Exception e) { File.WriteAllText(Environment.GetCommandLineArgs()[3], e.ToString()); }
        finally { Application.Current.Exit(); }
    }
}
