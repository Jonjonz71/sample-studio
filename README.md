# Sample Studio (for Chord Organ)

A free Windows app that makes new rhythms for [Chord Organ](https://github.com/Jonjonz71/chord-organ) from music you own.

Chord Organ needs every rhythm in 21 versions, one for each chord button. Sample Studio does the hard part. You give it three short loops (a major, a minor and a seventh chord) and it makes all 21, at the same tempo, ready to play.

**Download the ready-to-run app:** https://jonjonz71.github.io/audio-plugins/#sample-studio

## What it does

1. **Start with music you own.** A Suno track you made, or something you recorded yourself. The Suno Guide row can copy a ready-made Suno prompt to your clipboard and save a MIDI chord guide, so the song holds one chord at a time.
2. **Cut three loops.** Pick 2, 4 or 8 beats of a major chord, a minor chord and a seventh chord. The app shows the waveform, guesses the chord, warns you if the chord changes inside your cut, and helps line up the first beat.
3. **Make 21 chords.** Sample Studio shifts each loop up and down to every chord the organ needs, without changing the speed.
4. **Export.** Name your rhythm and click *Export 21 chords*. It is saved to `Documents\Chord Organ Rhythms`. In Chord Organ choose Rhythm → Rescan rhythms and it is ready to play.

You can save your work as a project and reopen it later. Press F1 in the app for the full guide.

**Only use audio you own or have permission to use.** Songs made on Suno's paid plans belong to you; songs from Suno's free plan do not. Don't use other people's records.

## System requirements

- Windows 10 (version 1809 or newer) or Windows 11, 64-bit
- **FFmpeg with the Rubber Band filter** (free, see below). Sample Studio does not include FFmpeg.
- About 170 MB of disk space, plus room for your projects

## Install FFmpeg (needed once)

Sample Studio uses FFmpeg's Rubber Band filter to change pitch without changing speed. The "essentials" builds of FFmpeg often leave it out, so use a **full** build.

**Easiest way:** open *Terminal* or *Command Prompt* and run

```
winget install Gyan.FFmpeg
```

Then close and reopen Sample Studio.

**Or by hand:**

1. Go to https://www.gyan.dev/ffmpeg/builds/ and download **ffmpeg-release-full.7z** (the "full" build includes Rubber Band).
2. Unzip it (7-Zip can open .7z files).
3. Either copy `bin\ffmpeg.exe` into the same folder as `SampleStudio.exe`, or add that `bin` folder to your Windows PATH.

**Check it worked:** in a new Command Prompt run `ffmpeg -hide_banner -filters | findstr rubberband`. You should see a line with `rubberband`. If FFmpeg is missing, Sample Studio tells you when it starts.

## Install Sample Studio (ready-made build)

1. Download `SampleStudio-0.5.0-win-x64.zip` from https://jonjonz71.github.io/audio-plugins/
2. Unzip it anywhere and run `SampleStudio.exe`. Nothing else needs installing (apart from FFmpeg above).

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows (x64).

```
git clone https://github.com/Jonjonz71/sample-studio.git
cd sample-studio
dotnet publish Studio.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o out
```

Then run `out\SampleStudio.exe` (with FFmpeg installed as above).

## Files

- `App.xaml.cs` – the window and all the buttons
- `Engine.cs`, `Dsp.cs` – audio loading, FFmpeg calls, tempo and chord detection
- `Editing.cs`, `Loops.cs` – crop, nudge, capture and loop handling
- `Guide.txt` – the in-app help (F1)

## License

Sample Studio is free software, released under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)). You may use, share and change it, but copies and changed versions must stay free and open source under the same license.

Sample Studio was written by ChatGPT (Codex) for John Jones. Third-party libraries are listed in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).

**Sample Studio is free.** If you paid for it, you were scammed. The official download is https://jonjonz71.github.io/audio-plugins/
