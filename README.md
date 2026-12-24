# ChartPlayer

ChartPlayer is a cross-platform application for playing along to charts in [OpenSongChart](https://github.com/mikeoliphant/OpenSongChart) format.

It runs as an application, or as a plugin (CLAP or VST3) inside your DAW so that you can use any other plugin you like (ie: guitar amp simulation) for your instrument sounds.

<img width="1709" height="1026" alt="ChartPlayer" src="https://github.com/user-attachments/assets/33707f01-6cd1-44c5-b855-0eed3ed742ea" />

# Features

* Support for guitar, bass, drums, keys and vocals
* Song browser with favorites, tags, play counts
* Very fast startup and song loading
* 3D, "note highway" display
* Note/chord detection
* Drum detection from MIDI device
* Pitch shifting of songs to match desired guitar tuning
* Adjustable song playback speed and transposition
* Tuner
* Section looping
* Voice commands

# Platforms Supported

ChartPlayer runs on Windows and Linux. Audio support is ASIO or JACK on Windows and JACK or ALSA on Linux.

Mac support is currently unavailable. It could be brought back, but will take some work. If you are a Mac user who is will to do some testing, please open an issue.

# Downloading

You can download ChartPlayer from releases section [here](https://github.com/mikeoliphant/ChartPlayer/releases/latest).

# Installing on Windows

Run the installer (**ChartPlayer-<version>-setup.exe**). It installs the ChartPlayer application and, if you choose, the plugin where your DAW looks for CLAP and VST3 plugins.

Or unpack the .zip file instead:

* **ChartPlayer**: the application. Run ChartPlayer.exe from that folder.
* **clap** and **vst3**: the plugin. Copy the **ChartPlayerPlugin** folder to "C:\Program Files\Common Files\CLAP", or **ChartPlayerPlugin.vst3** to "C:\Program Files\Common Files\VST3".

If you had an older version of the ChartPlayer VST installed, remove its "ChartPlayer" folder from your VST3 folder.

# Installing on Linux

Unpack the .tar.gz file (`tar -xzf ChartPlayer-<version>-linux-x64.tar.gz`):

* **ChartPlayer**: the application. Run ChartPlayer from that folder. It plays through JACK or ALSA.
* **clap** and **vst3**: the plugin. Copy the **ChartPlayerPlugin** folder to ~/.clap, or **ChartPlayerPlugin.vst3** to ~/.vst3. The plugin needs the [.NET 10 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) installed.

# Voice commands

ChartPlayer can be controlled by voice, in English. Speech is recognized on your computer, with [Vosk](https://alphacephei.com/vosk/). To set it up:

1. Download a small English model, such as **vosk-model-small-en-us-0.15**, from the [Vosk models page](https://alphacephei.com/vosk/models), and unpack it.
2. Connect a microphone to ChartPlayer's right input channel (the guitar is on the left one). In a DAW, route it there. In the application, choose two inputs in the audio settings: the guitar first, then the microphone.
3. In "Options", under "Voice", select the model's folder and turn voice control on.

Say "check one two", wait for "Listening...", then say a command:

* **While playing**: "play" and a song, an artist, or "*song* by *artist*"; "pause"; "continue"; "restart"; "loop start"; "loop end"; "show songs"; "show favorites"; "show tag", "add tag" or "remove tag" and a tag ("favorite" is one)
* **In the song list**: "play ..."; "next page"; "previous page"; "first page"; "last page"; "sort by" and a column; "show favorites"; "show tag" and a tag; "all songs"; "close". With no song playing, these don't need "check one two" first.

Only songs with a part for the current instrument are found.

# Where to get songs

ChartPlayer plays songs in the [OpenSongChart](https://github.com/mikeoliphant/OpenSongChart) format. There is a [ChartConverter tool for converting songs from other formats](https://github.com/mikeoliphant/ChartConverter).

# Building From Source

Make sure you clone this github repo recursively:

```bash
git clone --recurse-submodules https://github.com/mikeoliphant/ChartPlayer
```

First build the native libraries of [AudioDsp](https://github.com/mikeoliphant/AudioDsp) (pitch detection and other DSP) and [AudioDecode](https://github.com/mikeoliphant/AudioDecode) (song audio decoding), both submodules, with CMake and a C++20 compiler (Visual Studio 2022, or GCC 11 or newer):

```bash
cmake -S Dependencies/AudioDsp -B Dependencies/AudioDsp/build -DCMAKE_BUILD_TYPE=Release
cmake --build Dependencies/AudioDsp/build --config Release --parallel
cmake -S Dependencies/AudioDecode -B Dependencies/AudioDecode/build -DCMAKE_BUILD_TYPE=Release
cmake --build Dependencies/AudioDecode/build --config Release --parallel
```

Then building should be straightforward using Visual Studio, or `dotnet build ChartPlayer.sln`. AudioPlugSharp and UILayout come from NuGet.

Each build of ChartPlayerPlugin puts the plugin's CLAP and VST3 bundles in its output folder, in **clap** and **vst3**.

# Troubleshooting

If you are having trouble getting ChartPlayer to work, please check out troubleshooting instructions here:

https://github.com/mikeoliphant/ChartPlayer/blob/master/Troubleshooting.md
