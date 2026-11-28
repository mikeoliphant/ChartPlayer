# Troubleshooting

## Installing

Make sure that the plugin is installed where your DAW looks for plugins: "**ChartPlayerPlugin**" in your CLAP folder, or "**ChartPlayerPlugin.vst3**" in your VST3 folder. On Windows, these are normally "**C:\Program Files\Common Files\CLAP**" and "**C:\Program Files\Common Files\VST3**" (the installer puts them there). On Linux, they are "**~/.clap**" and "**~/.vst3**".

If you had an older version of ChartPlayer installed, remove its "**ChartPlayer**" folder from your VST3 folder, so your DAW doesn't find it twice.

The plugin needs .NET 10 installed on your system (the .NET Desktop Runtime on Windows, the .NET Runtime on Linux). You can get it here:

https://dotnet.microsoft.com/en-us/download/dotnet/10.0

The ChartPlayer application doesn't need .NET installed.

## ChartPlayer Plugin Doesn't Scan in DAW

If your DAW isn't loading the plugin, first make sure that you had it re-scan plugins after installing .NET 10.

If you are still having trouble, please check for log files here:

"**%appdata%\AudioPlugSharp**" on Windows, "**~/.config/AudioPlugSharp**" on Linux

Error messages here can help track down the problem.

## DAW Configuration

You will probably want two tracks in your DAW - one for ChartPlayer, and one for whatever plugin you want to use for your instrument effects.

ChartPlayer needs to be sent input from your instrument audio channel (or midi channel for drums/keys) if you want it to do detection.

**NOTE:** Make sure that the ChartPlayer track is armed for input even if you aren't doing note detection, as some DAWs will not run it properly in real-time sync if you do not.

## Reporting Problems

If you are having trouble, please get in touch. The best way is through opening an issue or a discussion here on GitHub.
