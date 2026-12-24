# Architecture & Agent Guide

ChartPlayer is a cross-platform application (and a CLAP/VST3 plugin) for playing along to charts in [OpenSongChart](https://github.com/mikeoliphant/OpenSongChart) format. It supports guitar, bass, drums, keys and vocals; it renders a 3D "note highway", detects notes/chords from input audio, gets drum parts from MIDI, shifts song pitch to match the guitar tuning, and offers a tuner.

## Directory Structure

```
.
├── ChartPlayer.sln          # Solution: app, plugin, images, shared projects and submodules' shared projects
├── Directory.Build.props   # Shared package versions (AudioPlugSharp, UILayout)
├── ChartPlayer/            # App (net10.0, WinExe): Program.cs starts AudioPlugSharpStandalone's host running the plugin
├── ChartPlayerPlugin/      # Plugin project (net10.0): builds the clap/ and vst3/ DAW bundles in its output
├── ChartPlayerShared/      # Shared project (shproj + projitems): the plugin class, game/scene/UI/player code
├── ChartPlayerImages/      # Image library (net10.0): font, UI SVGs and note-highway PNGs, embedded as resources
├── Dependencies/           # Submodules: OpenSongChart (SongFormat: .osz chart parsing), AudioDsp (C++ DSP + C# wrapper), AudioDecode (C++ decoding + C# wrapper)
├── .github/workflows/      # build.yml (PR/push), package.yml (per-RID packages), release.yml (GitHub release)
├── README.md               # Build, install, and usage instructions
├── Troubleshooting.md
├── LICENSE
└── Packaging/
```

Key facts:

- **App** (`ChartPlayer/ChartPlayer.csproj`): `OutputType=WinExe`, `net10.0`, references `AudioPlugSharpStandalone` and the plugin project. `Program.cs` runs the plugin via `StandaloneHost.ForPlugin<ChartPlayerPlugin>()`. Tiered compilation is disabled (`TieredCompilation=false`) in the app and plugin: tiering can cause dropouts at small buffer sizes.
- **Plugin** (`ChartPlayerPlugin/ChartPlayerPlugin.csproj`): the plugin class `ChartPlayerPlugin : AudioPluginUILayout` (defined in `ChartPlayerShared/ChartPlayerPlugin.cs`). It creates stereo input/output ports and the "HiHat Pedal" parameter, sets `HasMidiInput = true` (drums play through MIDI note input), and its build puts the CLAP and VST3 bundles in the output folder (`clap/`, `vst3/`). It references MonoGame.Framework.DesktopGL, AudioPlugSharpBridge, AudioPlugSharpUILayout, and the AudioDsp/AudioDecode C# wrapper projects (from the submodules). `ImageSheetIncludeReferences=true` and `ImageSheetMaxSize=2048`: the plugin build renders the images into shared image sheets.
- **Shared project** (`ChartPlayerShared/`): a C# shared project (`.shproj` + `.projitems`). The plugin imports its `.projitems`; new shared source files must be added to `ChartPlayerShared.projitems` to compile into the plugin (and app).
- **Images** (`ChartPlayerImages/`): `ImageSetLibrary=true`; the font, UI SVGs and note-highway PNGs are embedded resources. Nothing references it at run time; the plugin's build loads it and renders everything into image sheets.
- **Submodules** (`Dependencies/OpenSongChart`, `Dependencies/AudioDsp`, `Dependencies/AudioDecode`): must be cloned recursively. Their native libraries come from their CMake builds (`Dependencies/<name>/build`); the C# wrappers in `CSharp/<Name>/` are referenced by project.

## Build

Prerequisites: .NET 10 SDK, CMake and a C++20 compiler (Visual Studio 2022, or GCC 11 or newer). Clone recursively:

```bash
git clone --recurse-submodules https://github.com/mikeoliphant/ChartPlayer
```

Build the native libraries of AudioDsp (pitch detection and other DSP) and AudioDecode (song audio decoding), then build the solution:

```bash
cmake -S Dependencies/AudioDsp -B Dependencies/AudioDsp/build -DCMAKE_BUILD_TYPE=Release
cmake --build Dependencies/AudioDsp/build --config Release --parallel
cmake -S Dependencies/AudioDecode -B Dependencies/AudioDecode/build -DCMAKE_BUILD_TYPE=Release
cmake --build Dependencies/AudioDecode/build --config Release --parallel
dotnet build ChartPlayer.sln
```

AudioPlugSharp and UILayout come from NuGet (versions in `Directory.Build.props`). CI (`.github/workflows`) does the same: checkout with submodules, CMake builds the native libraries, then dotnet builds; `package.yml` builds per-RID packages (win-x64, linux-x64) called by Build/Release.

Platforms: Windows and Linux (audio via ASIO/JACK on Windows, JACK/ALSA on Linux). Mac is unsupported. The plugin needs the .NET 10 runtime on the machine running the DAW; the app does not.

## Key Runtime Flows

1. **Host and plugin**
   - App: `Program.cs` → `StandaloneHost.ForPlugin<ChartPlayerPlugin>()`; the plugin then runs in a context of its own through the app's `.deps.json`.
   - Plugin in a DAW: loaded by the AudioPlugSharp CLAP/VST3 adapters. `ChartPlayerPlugin : AudioPluginUILayout` provides stereo input/output ports, the hihat-pedal parameter, MIDI input, and save state. The editor is a UILayout layout (`ChartPlayerGame`, a `MonoGameLayout`) drawn into the window the adapter provides, rendered on its own thread with vsync (`UseEditorRenderThread = true`, `EditorClaimsAllKeys = true`).

2. **Songs**
   - `.osz` charts are parsed by the OpenSongChart `SongFormat` (imported via `SongFormat.projitems`). `SongIndex` indexes songs (favorites, tags, play counts). Per-part song data (`SongData`), section loop markers (`LoopMarkerStartSecond` / `LoopMarkerEndSecond`), and song settings (tuning mode, tempo/speed, transposition, lefty mode, bass-using-guitar, note display seconds).

3. **Playback and pitch shift**
   - `SongPlayer` plays decoded audio via the AudioDecode native library (`AudioFileMixer`, `WaveformRenderer`). Pitch shifting to match the desired guitar tuning is done through AudioDsp (`SongPlayer`, `SongPlayerSettings.TuningShiftByMidi`, semitone offset). Tuners use `TunerInterface`, `SongTunerTarget` (`TunerReading`, `StringTarget`).

4. **Note highway and note detection**
   - The active scene is chosen by the song's instrument: drums → `DrumPlayerScene3D`, keys → `KeysPlayerScene3D`, otherwise → `FretPlayerScene3D`. All derive from `ChartScene3D : Scene3D`; `Scene3D` provides camera, fog, and quad batch infrastructure.
   - Note/chord detection (`NoteDetector`, `NoteUtil` with `EChordType { Maj, Min }`) works on input frequencies; scenes draw notes on the highway using `NoteDisplaySeconds`, capo fret, and a semitone offset (`DetectSemitoneOffset`, e.g. bass using guitar tuning gets +12).
   - Drums: drum maps from the MIDI device (`MidiMap`, `MidiMapInterface`, `DrumUIMapping`).

5. **Images**
   - `ChartPlayerImages` embeds the font and textures; the plugin build renders them into image sheets (`ImageSheetIncludeReferences`, `ImageSheetMaxSize=2048`). The 3D scene draws every highway quad with the texture of the sheet's white pixel, so all images must share a sheet.

## Change Discipline

- Prefer small changes that fit the existing structure; keep the shared-project registration (`ChartPlayerShared.projitems`) in sync with new shared files.
- Keep the `net10.0` target and `TieredCompilation=false` in the app and plugin projects.
- User-facing behavior and configuration (new settings, MIDI maps, tuning behavior) must be documented in `README.md` / `Troubleshooting.md`.
- Distinguish source-level reasoning from runtime verification; changes to the native submodules (AudioDsp, AudioDecode) require rebuilding them with CMake and re-verifying.
- Each plugin build puts its CLAP and VST3 bundles in the output folder; keep those paths and the version in `ChartPlayerPlugin.csproj` consistent with the release workflow.
