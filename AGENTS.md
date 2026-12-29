# AAReborn

## What the project is

AAReborn is a 64-bit remake of Artificial Academy 2 (AA2) for Windows, Linux and Android. The goal is to keep the original game playable on modern hardware and preserve the community's character cards, class saves and mods.

Players use their existing AA2 installation. It supplies the original models, animations, audio and gameplay tables. AAReborn supplies the game executable, its own interface and artwork, and the code that interprets those files. The same application includes Creator for editing character cards and Poser for staging and animating scenes.

## How it was made

AAReborn was built by reverse engineering AA2 and reimplementing its behavior in Godot. The work combined disassembly and decompilation of the original executables with inspection of the archives, tables and files the game reads and writes. The AA2Unlimited (AA2U) source code provided a separate reference for its extensions. AI assisted with both the investigation and the implementation.

## Reverse-engineering rules

Use AA2 as the reference for original behavior and AA2U for the extensions it adds. When the purpose of a field or file is unclear, verify how the corresponding game or extension reads and uses it. Distinguish what you verified from what you inferred.

### Naming

- Infer meaning actively. Work out what a value is from how it is read, written, compared, and passed around, then give it a real descriptive name. Do not wait for certainty.
- If you are fairly sure, just use the name. If you are guessing, use your best name and add a short `// guess:` comment with the evidence.
- Use an origin-based placeholder (`unknownFlagAtOffset0x58`) only when you have no evidence at all.
- When later code reveals a better meaning, rename it everywhere and replace raw numbers with an enum or named constant.
- Do not stop to ask about naming. Pick a name and list your guesses in the final message.

### Algorithms

- If you can identify a known algorithm or format (codec, compression, hash, checksum, crypto, RNG), look for an established third-party library that implements it and use that instead of writing your own.
- A library must reproduce the original's output where that matters. Check variants, versions, parameters, and edge cases (frame sizes, padding, byte order, seeding) against known output from the original.
  If the library differs, either configure it to match or write a custom implementation.
- Write a custom implementation only when no suitable library exists or exact reproduction requires it. Keep it in one small class named after the algorithm and add nothing the original doesn't do.
- Adding a dependency for this is allowed without asking. Choose a well-maintained one with a compatible license, and name it in the final message.
- Use the standard library for everything that doesn't need to match the original bit for bit.

### Fidelity

Default: match the original's observable behavior. Style rules apply to how the code is written, never to what it does. Where a style rule would change behavior, behavior wins.

- You may fix bugs and improve bad design without asking, as long as every change is documented at the change site: `// DEVIATION: original <what it did>; now <what it does>. Reason: <why>`
- Odd behavior that might be intentional (quirks, strange edge cases, magic values): keep it unless clearly broken, and mention it in the final message.
- When I say "improve" or "rewrite", you have full freedom for that part. Everything else stays faithful.
- Keep guards, evaluation order, side effects, and integer width, signedness, and overflow unless you are making a documented deviation.
- Do not ask for permission mid-task. Decide, document, and report at the end.

### Final message

- List: guessed names, deviations (what it was and what it is now), quirks kept on purpose, and any libraries added with the algorithm they replace.

## How to build and run

### Requirements

Install Git, Git LFS, the .NET 11 SDK and Python. Python 3.12 or newer is recommended. Run commands from the repository root. If using a Python virtual environment, activate it before installing SCons so the build uses the same interpreter.

```sh
python -m pip install SCons==4.11.1
```

| Target  | Additional requirements                                                                                                                                                                                                                    |
|---------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Windows | Visual Studio 2022 or newer, or its Build Tools, with the Desktop development with C++ workload and Windows SDK.                                                                                                                           |
| Linux   | GCC or Clang, the standard C++ development tools, `pkg-config` and the Embree 4 development package.                                                                                                                                       |
| Android | JDK 17, Android SDK Platform 36, Build Tools 36.1.0 and NDK 29.0.14206865. Set `JAVA_HOME` and `ANDROID_HOME` to the JDK and SDK roots. On Windows the script also recognizes the default SDK location under `%LOCALAPPDATA%\Android\Sdk`. |

The first build needs network access. The script initializes the Godot submodule and fetches libopus, Embree on Windows and Swappy for Android. Android uses the Gradle wrapper included with Godot. Fetch the artwork with `git lfs pull` if the checkout contains LFS pointers.

Keep build paths relative to the repository. Discover installed tools through `PATH`, standard environment variables or the platform's toolchain discovery.

Keep the Godot submodule upstream and unmodified, including during builds and profiling. Implement rendering changes in the project using Godot's public APIs, shaders and the existing AAReborn module.

### Local development

1. Run `python native/build.py editor` to build the custom Godot 4.8 .NET editor and GodotSharp assemblies.
2. Run `dotnet build AAReborn.sln` to build the managed game.
3. Open `project.godot` with the editor in `native/godot/bin` and run the project.

For C# changes, the managed build is sufficient to check compilation. After changes under `native/aareborn`, rebuild the editor for local testing and the relevant template for each export.

### Release builds

Build the template for the target platform, then export the matching preset with the custom editor. The template contains the engine and native module. The export bundles them with the game and its resources.

| Target             | Template command                             | Export preset | Output                        |
|--------------------|----------------------------------------------|---------------|-------------------------------|
| Windows x64 AVX2   | `python native/build.py template` on Windows | `Windows`     | `build/windows/AAReborn.exe`  |
| Linux x64 AVX2     | `python native/build.py template` on Linux   | `Linux`       | `build/linux/AAReborn.x86_64` |
| Android ARM64 NEON | `python native/build.py android`             | `Android`     | `build/android/AAReborn.apk`  |

For command-line exports, pass `--headless --path . --export-release "Windows"` to the custom editor, replacing `Windows` with the desired preset. Keep the desktop executable with its accompanying files.

For Android, configure the JDK and SDK paths in Godot's editor settings. The signed release preset also requires a release keystore and credentials. Building the Android template alone requires no signing key.

### Pointing the game at AA2

- On desktop, `dataPath` in `config.json` points to the AA2 **data folder**. The config file lives beside the executable and relative paths resolve from that directory. If the file is absent, the game looks for `data` beside the executable.
- On Android, the player selects the **AA2 folder containing data**. The installation layer retains permission to access that folder through Android's document provider.

## Who owns what

**C#** in `game/scripts` owns game logic, UI, scene transitions, character assembly, asset loading and persistence. It chooses which motions to play, binds models to skeletons and controls when simulation runs.

**C++** in `native/aareborn` maintains skeleton hierarchies, samples and blends animations, simulates character physics and publishes the resulting bone transforms to Godot. It also decodes Opus audio.

**Godot** runs the scene tree, delivers input and renders the scene. The project defines its scenes, materials and visual effects in `game/scenes`, `game/scripts` and `game/shaders`.

### Project files

| Path                                      | Responsibility                                                                                  |
|-------------------------------------------|-------------------------------------------------------------------------------------------------|
| `AAReborn.sln` and `AAReborn.csproj`      | Solution structure, managed build settings, dependencies and embedded resources.                |
| `project.godot`                           | Godot project settings, entry scene, autoloads, input actions and rendering defaults.           |
| `game/scenes`                             | Godot scene resources defining node hierarchies, initial properties and script bindings.        |
| `game/scripts`                            | Game and editor behavior, including UI and scene elements constructed at runtime.               |
| `game/textures`                           | Artwork and textures shipped with AAReborn.                                                     |
| `game/themes`                             | Shared styles for Godot controls.                                                               |
| `game/shaders`                            | GPU programs and shared shader code for materials, lighting and visual effects.                 |
| `native/aareborn`                         | AAReborn's C++ module and its interface to Godot.                                               |
| `native/godot`                            | Unmodified Godot engine source pinned by the Git submodule.                                     |
| `native/build.py` and `native/release.py` | Native build automation and selection of engine modules for release builds.                     |
| `android/hardlinker`                      | Android background service and Gradle integration for Hardlinker, the clothing texture updater. |
| `export_presets.cfg`                      | Platform-specific export settings, template selection and output paths.                         |
| `LICENSE` and `licenses`                  | Project license and third-party notices.                                                        |

### Application, interface and rendering

| Folder under `game/scripts` | Responsibility                                                                                                    |
|-----------------------------|-------------------------------------------------------------------------------------------------------------------|
| `Scenes`                    | Application startup, screen composition, transitions and coordination between the UI and the active game session. |
| `Ui`                        | Shared controls, layout, input handling, sounds, dialogs and notifications.                                       |
| `Ui/Menus`                  | Menu screens, navigation and screen-specific interactions.                                                        |
| `Ui/Campus`                 | Presentation of the campus world and player interaction with its rooms, characters and activities.                |
| `Ui/Campus/Dialogue`        | Conversation presentation, speech playback and player responses.                                                  |
| `Ui/Encounter`              | Encounter controls, audiovisual playback and feedback to the encounter simulation.                                |
| `Ui/Creator`                | Character editing controls and interactive previews.                                                              |
| `Ui/Wardrobe`               | Outfit editing controls and preview interactions.                                                                 |
| `Rendering`                 | Shared room rendering, viewport sizing and camera controls.                                                       |

### Gameplay

| Folder under `game/scripts`        | Responsibility                                                                             |
|------------------------------------|--------------------------------------------------------------------------------------------|
| `Gameplay`                         | Active session, player selection, phase changes, saving, resuming and shared random draws. |
| `Gameplay/Campus`                  | Campus time, schedules, room rules, actor placement, navigation and movement.              |
| `Gameplay/Actions`                 | Eligibility, participant coordination and execution of player and NPC actions.             |
| `Gameplay/Actions/Activities`      | Player and NPC activities, group invitations, outings, visits and promised dates.          |
| `Gameplay/Actions/Conversations`   | Conversation state, player choices, NPC contact, responses and speech timing.              |
| `Gameplay/Actions/Dialogue`        | Selection and sequencing of dialogue for gameplay actions.                                 |
| `Gameplay/Actions/Encounters`      | NPC encounter execution, observation, approaches and interruptions.                        |
| `Gameplay/Actions/Reactions`       | Reaction controllers, bystanders, interventions, fights and recovery.                      |
| `Gameplay/AI`                      | NPC decision-making, planning and reactions.                                               |
| `Gameplay/Class`                   | Class composition, roster identity, club membership and class progress.                    |
| `Gameplay/Class/Social`            | Character statistics, relationships and rules for how interactions change them over time.  |
| `Gameplay/Class/Social/Encounters` | Social history, relationship changes and other character effects of encounters.            |
| `Gameplay/Encounters`              | Encounter styles shared with Poser, session state, progression and outcomes.               |
| `Gameplay/Events`                  | Scheduled events and their effects on the class and calendar.                              |
| `Gameplay/Modules`                 | AA2U module execution, event dispatch and runtime state.                                   |
| `Gameplay/Modules/Compatibility`   | Adaptation of AA2U module operations to AAReborn's gameplay systems.                       |
| `Gameplay/Modules/Triggers`        | Trigger definitions, binding, lowering, primitive operations and execution.                |

### Characters

| Folder under `game/scripts`       | Responsibility                                                                              |
|-----------------------------------|---------------------------------------------------------------------------------------------|
| `Characters`                      | Character identity and card data shared across the game and editors.                        |
| `Characters/Appearance`           | Appearance state, hair, skin and wardrobe catalogs, outfit rules and card overrides.        |
| `Characters/Creator`              | Editable character data, edit history and preparation of cards and their assets for saving. |
| `Rendering/Creator`               | Generation of card portraits and catalog previews, including thumbnail cache invalidation.  |
| `Characters/Personalities`        | Personality definitions, resources, Creator choices and campus movement tables.             |
| `Rendering/Characters`            | Character model assembly and rendering shared across scenes.                                |
| `Rendering/Characters/HighDetail` | Detailed actor rendering and animation setup for close-up views.                            |
| `Rendering/Characters/LowDetail`  | Lightweight avatar rendering and motion playback for the campus simulation.                 |
| `Rendering/Characters/Shared`     | Common rigging, materials, visibility rules and bindings to native animation and physics.   |
| `Rendering/Characters/Mmd`        | Adaptation of imported MikuMikuDance (MMD) motion to character rigs and cameras.            |

### Poser

| Folder under `game/scripts` | Responsibility                                                                     |
|-----------------------------|------------------------------------------------------------------------------------|
| `Poser`                     | Editable scene data, object hierarchy, environment, poses and animation sequences. |
| `Ui/Poser`                  | Scene editing interactions, timeline editing and playback controls.                |
| `Rendering/Poser`           | Scene construction, motion playback and object physics.                            |
| `Storage/Poser`             | Scene file storage and management of embedded and external assets.                 |

### Assets, audio and settings

| Folder under `game/scripts` | Responsibility                                                                             |
|-----------------------------|--------------------------------------------------------------------------------------------|
| `AssetLoading`              | Resolution, loading and caching of game assets across archives, loose files and overrides. |
| `Audio`                     | Audio stream preparation, character voice selection and playback synchronization.          |
| `Audio/Encounter`           | Encounter voice catalogs, cue selection and playback timing.                               |
| `Settings`                  | Definitions and active values of player preferences.                                       |

### AA2 tables and file formats

Each system owns the meaning of the AA2 tables it uses. For example, the NPC planner owns action columns, the personality catalog owns character definitions, and encounter rendering owns prop placement. AssetLoading locates the files and Formats decodes the rows.

| Folder under `game/scripts`   | Responsibility                                                                 |
|-------------------------------|--------------------------------------------------------------------------------|
| `Formats`                     | Shared binary I/O helpers and subtitle parsing.                                |
| `Formats/Original`            | Readers and writers for AA2 data formats, including table decoding.            |
| `Formats/Original/Archives`   | Archive indexes and decoding of packed entries.                                |
| `Formats/Original/Cards`      | Encoding and decoding of AA2 character cards and Creator presets.              |
| `Formats/Original/ClassSaves` | AA2 class records and the layout of the appended AAReborn save data.           |
| `Formats/Original/Models`     | Decoding of models, skeletons, animation, lighting and physics data.           |
| `Formats/Original/Textures`   | Texture decoding and pixel format conversion.                                  |
| `Formats/AA2U`                | AA2U extensions to cards and saves, bundled assets and module program formats. |
| `Formats/Mmd`                 | Decoding of imported MMD motion files.                                         |
| `Formats/Reborn`              | AAReborn's own file formats and binary extensions to saved game state.         |

### Storage

| Folder under `game/scripts` | Responsibility                                                                            |
|-----------------------------|-------------------------------------------------------------------------------------------|
| `Storage`                   | File management for game data, user content and engine logs.                              |
| `Storage/Cache`             | Disk cache limits, cleanup, publication and Creator catalog thumbnails.                   |
| `Storage/Cards`             | Local cards, BepisDB downloads, Creator exports and bundled asset installation.           |
| `Storage/Hardlinker`        | Clothing texture updates and management of the mapping between slots and texture folders. |
| `Storage/Images`            | Photo imports, PNG exports and screenshot storage.                                        |
| `Storage/Installation`      | Desktop configuration, platform file access, Android documents and permissions.           |
| `Storage/Logging`           | Godot log capture and background engine log writing.                                      |
| `Storage/Modules`           | Discovery and loading of installed AA2U modules.                                          |
| `Storage/Poses`             | Pose import, export and library previews for Creator and Poser.                           |
| `Storage/Presets`           | Clothing preset storage and retrieval.                                                    |
| `Storage/Saves`             | Class save discovery, loading, writing and deletion.                                      |
| `Storage/Settings`          | Installation preferences and the desktop startup display override.                        |

### Native module

| Path under `native/aareborn` | Responsibility                                                                                          |
|------------------------------|---------------------------------------------------------------------------------------------------------|
| `register_types.cpp`         | Registers Godot classes and the singleton, connects frame callbacks and manages module lifetime.        |
| `native_api.cpp`             | Checks the API version and publishes the 13 domain tables used by the C# NativeApi loader.              |
| `animation/`                 | Decodes and samples XA tracks, maps poses and runs encounter playback and timing.                       |
| `rig/`                       | Owns the bone hierarchy, joint commands, pose submission, head placement, picking and skin publication. |
| `model/`                     | Fits proportions, applies appearance adjustments and sliders, composes frames and binds skins.          |
| `face/` and `rendering/`     | Evaluate gaze, expressions and morphs, then prepare surfaces, materials and draw submissions.           |
| `playback/`                  | Advances clocks, voice, appearance and procedural motion.                                               |
| `mmd/` and `sequence/`       | Retarget imported motion and evaluate timed sequence tracks.                                            |
| `campus/`                    | Binds and updates campus avatars, including their hair simulation.                                      |
| `physics/`                   | Coordinates character simulation, rigid bodies, hair, liquid, body springs and cloth.                   |
| `simd/`                      | Provides shared vector operations for pose, transform and simulation code.                              |
| `audio.cpp`                  | Decodes Opus audio using libopus.                                                                       |
| `compression.cpp`            | Owns the Zstandard compression and decompression interface.                                             |
| `coreclr/host.cpp`           | Hosts the managed runtime on Android in a separate library.                                             |
