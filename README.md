# ChartPlayer

ChartPlayer is a cross-platform application for playing along to charts in [OpenSongChart](https://github.com/mikeoliphant/OpenSongChart) format.

It runs as an application, or as a plugin (CLAP or VST3) inside your DAW so that you can use any other plugin you like (ie: guitar amp simulation) for your instrument sounds.

<img width="1709" height="1026" alt="ChartPlayer" src="https://github.com/user-attachments/assets/33707f01-6cd1-44c5-b855-0eed3ed742ea" />

# Features

* Support for guitar, bass, drums, keys and vocals
* Song browser
* Very fast startup and song loading
* 3D, "note highway" display
* Note/chord detection
* Pitch shifting of songs to match desired guitar tuning
* Adjustable song playback speed
* Section looping

# Platforms Supported

ChartPlayer runs on Windows and Linux.

# Downloading

You can download ChartPlayer from releases section [here](https://github.com/mikeoliphant/ChartPlayer/releases/latest).

# Installing on Windows

Run the installer (**ChartPlayer-<version>-setup.exe**). It installs the ChartPlayer application and, if you choose, the plugin where your DAW looks for CLAP and VST3 plugins.

Or unpack the .zip file instead:

* **ChartPlayer**: the application. Run ChartPlayer.exe from that folder.
* **clap** and **vst3**: the plugin. Copy the **ChartPlayerPlugin** folder to "C:\Program Files\Common Files\CLAP", or **ChartPlayerPlugin.vst3** to "C:\Program Files\Common Files\VST3".

# Running under Jack in Linux

If you had an older version of ChartPlayer installed, remove its "ChartPlayer" folder from your VST3 folder.

# Installing on Linux

Unpack the .tar.gz file (`tar -xzf ChartPlayer-<version>-linux-x64.tar.gz`):

* **ChartPlayer**: the application. Run ChartPlayer from that folder. It plays through JACK or ALSA.
* **clap** and **vst3**: the plugin. Copy the **ChartPlayerPlugin** folder to ~/.clap, or **ChartPlayerPlugin.vst3** to ~/.vst3. The plugin needs the [.NET 10 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) installed.

# Where to get songs

ChartPlayer plays songs in tne [OpenSongChart](https://github.com/mikeoliphant/OpenSongChart) format. There is a [ChartConverter tool for converting songs from other formats](https://github.com/mikeoliphant/ChartConverter).

# Building From Source

Make sure you clone this github repo recursively:

```bash
git clone --recurse-submodules https://github.com/mikeoliphant/ChartPlayer
```

Building should be straightforward using Visual Studio.


The plugin's CLAP and VST3 bundles need AudioPlugSharp's native adapters, built with CMake:

```bash
cd Dependencies/AudioPlugSharp/AudioPlugSharpBridge
cmake -S Native -B bin/native-build -DCMAKE_BUILD_TYPE=Release
cmake --build bin/native-build --config Release --target stage_adapters
```

After that, each build of ChartPlayerPlugin puts the bundles in its output folder, in **clap** and **vst3**.
