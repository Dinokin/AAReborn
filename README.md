# AAReborn

AAReborn is a recreation of **Artificial Academy 2** in Godot and C#. We're working to make the full original game playable using its original assets. We want the daily routines, interactions, and little surprises to feel like AA2, while fixing bugs, making modding easier, and supporting the characters and mods players already use.

We're open to anything, from tiny quality-of-life changes to new mechanics or ideas that take the game somewhere unexpected. Pitch an idea in an issue or send a pull request with something you've built. Early experiments are welcome too. Perhaps we can build a community AA3.

## Where things stand

You can already run AAReborn and try parts of the game. It's early days, so expect bugs and unfinished features.

## A note on AI

We used AI tools for a substantial share of the research into how AA2 works and the code behind AAReborn.

## Getting started

AAReborn loads the original archives and assets from your AA2 `data` folder. For the default setup, place that folder next to the AAReborn executable and launch the game.

### Android

On your phone, put your AA2 `data` folder inside an `AA2` folder. Open AAReborn, tap **Choose AA2 folder**, and grant access to the parent `AA2` folder. AAReborn saves screenshots under `AA2/AAReborn/screenshots`.

Drag with one finger to orbit the camera in Creator, Wardrobe, and encounters. Drag with two fingers to pan and pinch to zoom. Use **−** and **+** in the encounter HUD to adjust animation speed.

To build the ARM64 APK, open the project in Godot 4.7.2 .NET with the .NET 10 SDK. Configure JDK 17 and the Android SDK in Editor Settings, install the matching .NET export templates, and choose **Project → Install Android Build Template**. The Gradle template uses Android SDK Platform 36, Build Tools 36.1.0, and NDK 29.0.14206865. Create the `build/android/` directory, then export the **Android** preset to `build/android/AAReborn.apk`.

## Get involved

Anyone can help, whether you've played AA2 for years or just tried your first build.

- **Playtest a build** with different characters, situations, or settings. Tell us about crashes, broken controls, or anything that feels off.
- **Compare with the original** and flag missing features or differences in interactions, timing, visuals, animations, or sound.
- **Help with research or code** by investigating a game format or behavior, implementing a missing feature, or fixing a bug.

When you open an issue for a bug, tell us how to reproduce it, what you expected, what happened, and what game or mod setup you used. If you tried the same thing in the original AA2, tell us what you observed there. Screenshots and short recordings help us see what you saw.
