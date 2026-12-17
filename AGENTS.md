# Reverse engineering

## Naming
- Infer meaning actively. Work out what a value is from how it is read, written, compared, and passed around, then give it a real descriptive name. Do not wait for certainty.
- If you are fairly sure, just use the name. If you are guessing, use your best name and add a short `// guess:` comment with the evidence.
- Use an origin-based placeholder (`unknownFlagAtOffset0x58`) only when you have no evidence at all.
- When later code reveals a better meaning, rename it everywhere and replace raw numbers with an enum or named constant.
- Do not stop to ask about naming. Pick a name and list your guesses in the final message.

## Algorithms
- If you can identify a known algorithm or format (codec, compression, hash, checksum, crypto, RNG), look for an established third-party library that implements it and use that instead of writing your own.
- A library must reproduce the original's output where that matters. Check variants, versions, parameters, and edge cases (frame sizes, padding, byte order, seeding) against known output from the original.
  If the library differs, either configure it to match or write a custom implementation.
- Write a custom implementation only when no suitable library exists or exact reproduction requires it. Keep it in one small class named after the algorithm and add nothing the original doesn't do.
- Adding a dependency for this is allowed without asking. Choose a well-maintained one with a compatible license, and name it in the final message.
- Use the standard library for everything that doesn't need to match the original bit for bit.

## Fidelity
Default: match the original's observable behavior. Style rules apply to how the code is written, never to what it does. Where a style rule would change behavior, behavior wins.

- You may fix bugs and improve bad design without asking, as long as every change is documented at the change site: `// DEVIATION: original <what it did>; now <what it does>. Reason: <why>`
- Odd behavior that might be intentional (quirks, strange edge cases, magic values): keep it unless clearly broken, and mention it in the final message.
- When I say "improve" or "rewrite", you have full freedom for that part. Everything else stays faithful.
- Keep guards, evaluation order, side effects, and integer width, signedness, and overflow unless you are making a documented deviation.
- Do not ask for permission mid-task. Decide, document, and report at the end.

## Final message
- List: guessed names, deviations (what it was and what it is now), quirks kept on purpose, and any libraries added with the algorithm they replace.

# Repository layout and ownership

AAReborn is a Godot .NET recreation of Artificial Academy 2 that uses the original AA2 game data. The repository contains the game code and Godot resources.

## Project layout

| Path | Responsibility |
| --- | --- |
| `AAReborn.sln` and `AAReborn.csproj` | The game targets .NET 10 and uses Godot.NET.Sdk 4.8.0. The project compiles `game/scripts/**/*.cs` and includes the Concentus and M PLUS 1p notices when publishing. |
| `project.godot` | Godot entry scene, autoload order, viewport, input actions, and rendering defaults. The entry point is `game/scenes/Startup.tscn`. |
| `export_presets.cfg` | Windows x64, Linux x64, and Android ARM64 presets. Outputs go under `build/`. The presets use custom templates under `native/godot/bin/`. Android uses a Gradle build under `android/custom-4.8/`. |
| `game/scenes` | Godot scene resources for startup, title, class setup, roster, bedroom, campus, save selection, and settings. Scene scripts resolve through `game/scripts`. |
| `game/shaders` | Character materials and effects, encounter props, room blending, and shared lighting and color includes. |
| `game/themes`, `game/icon.png`, and `game/icon.ico` | Shared UI themes, the Godot project icon, and the native Windows icon. |
| `LICENSE` and `licenses` | Project license and third-party notices for Concentus and M PLUS 1p. |
| `README.md` and `AGENTS.md` | Player and contributor introduction, and repository-specific engineering guidance. |
| `.editorconfig` and `.gitignore` | Source formatting and local workspace exclusions. |

Build the game from the repository root with `dotnet build AAReborn.sln`. The independent `native/godot` submodule pins Godot 4.8 stable. Use Python 3.11+ with SCons 4.11.1 and the platform build tools. Run `python native/build.py editor` to build the .NET editor and GodotSharp assemblies, then open `project.godot` with the editor in `native/godot/bin`.

Character animation requires the built-in module in `native/aareborn`. The module samples XA, maintains character bone hierarchies and submits changed skin transforms directly to RenderingServer. Godot builds from the unmodified submodule. The managed character physics retain ownership of bone writeback.

Run `python native/build.py template` on Windows or Linux for the host x64 AVX2 release template. Windows uses MSVC and deploys Embree 4.4.0 and its notices to `build/windows` alongside the export. Linux requires the Embree 4 development package. Run `python native/build.py android` with JDK 17 and the Android SDK and NDK installed for the single ARM64 NEON release template.

Godot loads `Assets`, `GameSettings`, `GameSession`, and `GameInstance` in that order. `GameInstance` configures access to the AA2 installation. On desktop it reads `dataPath` from `config.json` beside the executable, or uses the `data` folder beside the executable when there is no config file. Relative `dataPath` values resolve from the executable directory. On Android, the startup screen lets the player select the AA2 folder containing `data`. The installation layer persists the granted access for later launches.

The startup screen checks the installation and opens `Title.tscn`, which attaches `GameRoot`.

## Script organization

`game/scripts` is the root `AAReborn` namespace. Each folder adds the matching namespace segment with the same spelling and capitalization. For example, `game/scripts/Gameplay/Campus/CampusWorld.cs` declares `AAReborn.Gameplay.Campus`. Keep partial files with their type in the owning folder. When moving a Godot script or shader, move its `.uid` sidecar with it and update affected scene bindings, autoload paths, and shader includes.

### Application, interface, and rendering

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `Scenes` | `GameInstance` configures installation access. `GameRoot` composes screens, handles scene transitions and global shortcuts, and coordinates music, save prompts, and encounter presentation. |
| `Ui` | Shared menu controls and input helpers, sounds, modal handling, and the notification queue. |
| `Ui/Menus` | Startup and title menus, class setup, club and roster screens, load and settings screens, and the bedroom interface. |
| `Ui/Campus` | Campus input, HUD, map, room and population views, and presentation of travel, scheduled periods, and activities. |
| `Ui/Campus/Dialogue` | Campus conversation panels, lines, choices, actor presentation, and scheduled dialogue. |
| `Ui/Encounter` | Encounter controls, camera and animation playback, voice and effects, and interruption presentation. The screen supplies readiness and hit observations to the encounter session. |
| `Ui/Creator` | Character editing controls, catalog, and preview and save interaction. |
| `Ui/Wardrobe` | Outfit editor, preview interaction, preset selection, and apply and cancel controls. |
| `Rendering` | Shared room geometry rendering, viewport resolution, camera commands, and display shortcut mapping. |

### Gameplay

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `Gameplay` | `GameSession` owns the active class and selected player, the bedroom and campus lifecycle, period checkpoints, gameplay handoffs, and adoption of saved class state. |
| `Gameplay/Campus` | `CampusWorld` owns actor locations, placement, and motion. The period clock, school-day state, schedule, navigation, player travel, and campus music rules live here. |
| `Gameplay/Actions` | `CampusAutonomy` executes NPC routines and manages reservations and interactions. The conversation session, player activities, groups, and action routing own eligibility, participants, and command results. |
| `Gameplay/Actions/Dialogue` | Selects lines, speaker roles, and speech sequences for gameplay actions using authored dialogue data. |
| `Gameplay/AI` | NPC planning, reactions, idle behavior, and simulation math and random helpers. |
| `Gameplay/Class` | Class and club data, roster and selected-player identity, and snapshots of class progress. |
| `Gameplay/Class/Social` | Live actor stats, relationships, memories, opinions, activity state, and the rules for conversations, conflicts, romance, group actions, aftermath, and day and period settlement. |
| `Gameplay/Encounters` | Encounter requests, routes and positions, the live session, AI sequencing, phase and role changes, observer reactions, and interruption and hit outcomes. |
| `Gameplay/Events` | Campus period events, scheduled results and announcements, and calendar and terminal outcome coordination. |
| `Gameplay/Modules` | `AauModuleSession` runs AA2Unlimited module programs, dispatches events, and owns live module state. |
| `Gameplay/Modules/Compatibility` | Compatibility procedures for module calls involving encounter and relationship snapshots, investigations, and roster returns. |

### Characters

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `Characters` | `RosterMember` represents a character card and its identity as used across the game. |
| `Characters/Appearance` | Outfit and wardrobe rules, appearance state, and interpretation and application of card overrides. |
| `Characters/Creator` | The editable character document, catalog choices, undo and redo, and composition of card data and its required assets. |
| `Characters/Creator/Rendering` | Creator card images, preview thumbnail rendering, background thumbnail work, and thumbnail cache keys and dependencies. |
| `Characters/Personalities` | Creator-facing presentation of personality choices. The authored personality catalog lives in `Content/Original`. |
| `Characters/Rendering` | Shared character model assembly and card image rendering. |
| `Characters/Rendering/HighDetail` | Detailed previews and encounter visuals, including motion, expressions, eyes, lighting, props, and wardrobe presentation. |
| `Characters/Rendering/LowDetail` | Campus avatars, materials, motion playback, and low-detail hair physics. |
| `Characters/Rendering/Shared` | Reusable rigging, figure and face animation, gaze, mesh visibility, materials, lighting, textures, and physics. |

### Assets, audio, and settings

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `AssetLoading` | `Assets` uses the installation file layer to locate archives and loose files, resolve and cache asset reads, and coordinate model overrides and background preparation. |
| `Audio` | Decodes audio, resolves character voices, selects karaoke tracks, and supplies mouth animation and music transition helpers. |
| `Audio/Encounter` | Selects encounter voice and preference cues from authored data and live playback context. |
| `Settings` | Preference schema and live values for display, sound, controls, encounter AI, and extended saves. |

### Original content and file formats

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `Content/Original` | Gives names and meaning to original resource rows and catalogs. It supplies campus layouts, paths and anchors, dialogue and activity results, social and planner tables, personalities, hair, wardrobe, and encounter content. |
| `Formats` | Shared binary format helpers and subtitle file parsing. |
| `Formats/Original` | Common AA2 settings, table, wardrobe, pose, gaze, and camera formats. |
| `Formats/Original/Archives` | PP and PPX archive indexes and entry decoding. |
| `Formats/Original/Cards` | Original PNG card envelope, native fields, recorded abilities and appearance, and Creator presets. |
| `Formats/Original/ClassSaves` | Native class-save records and progress, including status, relationship data, and removed-member records. `ClassSaveFile` also reads and writes the trailer that carries Reborn state. |
| `Formats/Original/Models` | XX meshes and rigs, XL lighting, XA animation, BPS physics, SVI figure data, KYS hair descriptors, and TTY chest presets. |
| `Formats/Original/Textures` | Native BMP and DDS decoding and texture normalization. |
| `Formats/AA2U` | AA2Unlimited card appearance metadata, bundled assets, saved card styles, and module program encoding and decoding. |
| `Formats/Reborn` | Reborn clothing presets and binary class-save payloads for campus snapshots and AA2Unlimited module state. |

### Storage

| Folder under `game/scripts` | Responsibility |
| --- | --- |
| `Storage/Cards` | Lists, imports, transfers, and publishes cards. It installs loose character assets and owns Creator thumbnail files and manifests. |
| `Storage/Installation` | File access to the AA2 installation on desktop and through Android's document provider, including persisted folder permissions. |
| `Storage/Modules` | Finds loose AA2Unlimited modules under `data/override/module` and loads them through the format reader. |
| `Storage/Presets` | Locates and writes clothing preset files. |
| `Storage/Saves` | Lists, reads, writes, and deletes class saves. It handles original AA2 and AA2Unlimited saves and Reborn resume data through the format layer. |
| `Storage/Screenshots` | Writes PNG screenshots to `AAReborn/screenshots` alongside `AAReborn/subtitles` in the selected AA2 installation. |
| `Storage/Settings` | Reads and writes the installation's `setting.ini`. |

## Ownership across features

- `GameRoot` connects the active screens to `GameSession`. UI sends commands from input and reports fade, asset, animation, and playback milestones. Gameplay validates and commits player handoffs, room changes, dialogue results, period settlement, and encounter outcomes.
- `Storage/Installation` handles platform-specific file access. `AssetLoading` supplies bytes from the installation. `Formats` handles physical encoding and decoding. `Content/Original` turns authored values into typed data. Gameplay, character rendering, and Audio apply that data in their own contexts. For example, Gameplay chooses the campus music context and timing, while the audio and scene code handle stream playback.
- Character or class state is captured by its runtime owner. The format and storage layers encode and publish it. `GameSession` adopts the returned native save state after a successful write. `CreatorDocument` composes a card and its loose assets for Storage to publish together.
- `Gameplay/Modules` runs decoded AA2Unlimited programs. Module runtime state is stored as generic nested key-value data in the Reborn binary class save.
