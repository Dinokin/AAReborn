# AAReborn

AAReborn is a recreation of **Artificial Academy 2** in Godot and C#. Its goal is to reproduce AA2 in a new engine, make it more moddable, and get rid of issues present in the original game. It aims to maintain backward compatibility with all existing AA2 mods and characters; forward compatibility is not a goal.

## Current state

AAReborn is in an early stage. It has a **working skeleton**, but it is not yet playable. AI, AA2 Unlimited support, and proper modding support are among the major pieces still need work. Existing behavior and presentation also need to be compared with the original.

## Running the project

AAReborn requires the original game's `data` folder. Create a `config.json` beside the AAReborn executable and set `dataPath` to the full path of that folder. Relative paths are resolved from the folder containing `config.json`. For example:

```json
{
  "dataPath": "C:/Games/AA2/data"
}
```

AAReborn reads assets from the original archives and files at runtime; the original game data is not included here. Use your own copy of the game.

You can obtain AA2 [HERE](https://tsukiyo.me/AAA/AA2MiniPPX.xml)

## Help wanted

This project needs help to become a complete game. You do not need to be a programmer to contribute. In particular, help with any of the following would be welcome:

- **Testing:** Try the existing features with different characters, situations, and settings. Report crashes, broken controls, visual or audio problems, and anything that feels wrong.
- **Comparing with the original:** Find missing features, incorrect or inconsistent behavior, and differences in interactions, animations, timing, visuals, or sound. Please distinguish what you observed from what you suspect.
- **Development and research:** Help investigate original game behavior and data, implement missing systems, fix bugs, and improve performance and compatibility.
- **Documentation:** Help explain how to set up, play, test, and contribute to the project.

Please report problems by opening an issue in the project's repository. Describe what you expected and what happened, the steps to reproduce it, and relevant game or mod setup. Screenshots or short recordings can help. If you can reproduce a difference in the original game, describe the conditions there too. Contributions and pull requests are welcome.
