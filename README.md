# Character Studio

Character Studio is a BepInEx plugin for **[Chill with You: Lo-Fi Story](https://store.steampowered.com/app/3548580/Chill_with_You_Lo-Fi_Story/)** on Windows. Load a VRM 0.x avatar directly in the game and adjust its pose, size, brightness and accessories. Each model gets its own settings file.

## Install

1. Install [BepInEx 5.4.23.6](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) for **Chill with You: Lo-Fi Story** and run the game once.
2. Close the game.
3. Open BepInEx/config/BepInEx.cfg and set HideManagerGameObject to true under the [Chainloader] section: (Let me know if other plugins require this to be off tho...)
```
[Chainloader]
HideManagerGameObject = true
```
4. Copy `CharacterStudio.dll` and `ChillVrmRuntime.dll` from a release or your own build into `BepInEx/plugins`.
5. Put your `.vrm` files in `BepInEx/plugins/CustomCharacters`. Create the folder if needed.
6. Enter the room, press **F8**, select an avatar and click **Load**.

## Controls

| Key | Action |
| --- | --- |
| F8 | Open or close Character Studio. Drag the header to move it. |
| F10 | Load the selected avatar or restore the original character. |
| F9 | Write a diagnostic report when debugging is enabled. |

## Screenshots

The studio panel lets you fit and manage a loaded avatar in game. These examples show the panel and the avatar in the room during desk activities.

<p align="center">
  <img src="Screenshots/ui-mod.png" alt="Character Studio model fitting panel in game" width="32%">
  <img src="Screenshots/replaced.png" alt="Loaded VRM avatar seated in the room" width="64%">
</p>

<p align="center">
  <img src="Screenshots/replaced-2.png" alt="Loaded VRM avatar working at the desk" width="96%">
</p>

### Fitting an avatar

Start with **Auto Fit** in Model & Hands. Adjust head size and position first, then hand follow and wrist offsets. Use brightness to fine-tune the avatar without affecting the room. Hair Guard can reduce chair clipping but may also affect standing poses.

In **Accessories**, hide, move or resize individual items. Auto Lift is enabled for new model profiles and estimates glasses and headset height. Use the glasses depth slider to adjust glasses forward or backward manually, as for now no reliable calculation has been made yet.

Studio saves changes beside each VRM. For example, `Avatar.vrm` uses `Avatar-config.ini`. Keep both files together when moving a model.

### Animations

**Room actions** uses the game's own activity transitions. Start a Pomodoro at the desk to switch between PC, book and report work. Desk breaks offer activities such as music, reading and tea. The game controls the timer and can prioritize conversations or refills.

**Clip preview** plays a clip on the avatar while furniture stays in place. Some poses can clip through props. Room actions depend on internal game methods and may need updates after a game patch.

## Keybinds

Change the studio, model toggle and debug keys in `BepInEx/config/local.chillwithyou.characterstudio.cfg` under `[Keybinds]`. Close and restart the game for changes to take effect. Debug reports also need to be enabled under `[Debug]`.

## Startup and diagnostics

**Load last avatar at startup** is on by default. Studio waits for the room to load and restores the last successfully loaded avatar. Revert applies to the current session. Turn the startup toggle off in F8 to start future sessions with the original character.

When upgrading without a saved selection, Studio picks a single VRM if it already has a profile. With multiple models, load your preferred one once. A missing remembered file leaves the original character visible.

After the first launch, global settings live in `BepInEx/config/local.chillwithyou.characterstudio.cfg`. Keybinds are under `[Keybinds]`. Close the game before editing. To enable debug reports, change the existing debug setting and restart.

```ini
[Debug]
Enabled = true
```

Check `BepInEx/LogOutput.log` for loading errors. F9 appends scene and model details to `BepInEx/CharacterStudio-Debug.txt`. Review reports before sharing them.

## Build from source

Use the .NET SDK (developed with .NET 10), a local game installation and BepInEx 5. Both projects target .NET Standard 2.1. UniVRM 0.128.0 runtime source is a separate dependency. UniVRM 0.128.0 is included as a Git submodule.

The build looks under the default Steam library in Program Files (x86). For another library, create `Game.local.props` beside `CharacterStudio.csproj` and replace the example path with the folder containing `BepInEx` and `Chill With You_Data`.

The runtime project defines `UNITY_5_6_OR_NEWER` to match the game's Unity version. UniVRM 0.128.0 uses this symbol for its `upperChest` bone mapping; without it, the older fallback can map `upperChest` to `LastBone` and fail while importing some VRMs.

```xml
<Project>
  <PropertyGroup>
    <GameDir>D:\SteamLibrary\steamapps\common\Chill with You Lo-Fi Story</GameDir>
  </PropertyGroup>
</Project>
```

From the repository root, run

```powershell
dotnet build CharacterStudio.csproj -c Release
```

Copy only these two files into `BepInEx/plugins`.

- `bin/Release/netstandard2.1/CharacterStudio.dll`
- `Runtime/bin/Release/netstandard2.1/ChillVrmRuntime.dll`

The local path override, game assemblies, avatars, generated profiles, diagnostics and release archives are excluded from Git.

## Try it with the Hatsune Miku model

The model used while developing and testing Character Studio is [Tomarudo-style Hatsune Miku NT](https://booth.pm/en/items/3226395), available as a free download from its creator on BOOTH. The listing includes a VRM file. Download it, then place the VRM in `BepInEx/plugins/CustomCharacters`.

Follow the creator's current terms and the [Piapro Character License](https://piapro.jp/license/pcl/summary). The BOOTH listing prohibits redistribution and commercial use. 

## TODO
- Add support for loading VRM 1.0 avatars.
- Test compatibility with additional VRM models.
- Support UnityPackage to convert to VRM.

## Third-party code

The runtime uses selected C# sources from [UniVRM 0.128.0](https://github.com/vrm-c/UniVRM/tree/v0.128.0). Preserve the [UniVRM](UniVRM-0.128.0/LICENSE.txt), [UniGLTF](UniVRM-0.128.0/Packages/UniGLTF/LICENSE.md), [VRM](UniVRM-0.128.0/Packages/VRM/LICENSE.md) and [MToon](UniVRM-0.128.0/Packages/VRM/MToon/LICENSE) notices when distributing the runtime.
