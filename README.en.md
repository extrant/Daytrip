<p align="center"><img src="Daytrip/images/icon.png" width="128" alt="Daytrip"></p>

<h1 align="center">Daytrip</h1>

<p align="center"><a href="README.md">简体中文</a> | <b>English</b></p>

<p align="center">Step into Eorzea straight from the title screen to scout locations and take photos—no login, no game time used.</p>

![Walking into Lower La Noscea from the title screen](docs/screenshot.jpg)

A Dalamud plugin for FINAL FANTASY XIV. Click a single button to enter the game world, walk to your favorite spot, and open the game's built-in GPose. From the moment you click start until you close the game, the client stays completely offline.

- **909 maps**: Cities, overworld zones, dungeons, trials, raids, and housing districts—just click a preview card to go.
- **Stand anywhere**: Double-click the map to teleport, nudge your position in any direction, remove invisible walls, and walk through solid obstacles.
- **Set the mood**: Adjust the time of day, weather, and seasonal event decorations on the fly.
- **Duty arenas**: Switch arenas, floors, doors, and mechanisms. Duties load in their default starting state.
- **Photo spots**: Save your exact position, facing, and camera angle to return in one click. All 340 Sightseeing Log vistas are built in.
- **Minions**: Summon any minion and trigger their idle animations.

> **This plugin is experimental and may crash.** Once used, you cannot log in normally during the same session—restart the game to play online again.
> Tested on the Chinese client only. Third-party plugins are not supported by SQUARE ENIX; use at your own risk.

## Install

1. Open Dalamud Settings → Experimental → Custom Plugin Repositories, add the URL below, and save:

   ```
   [https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json](https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json)
   ```

2. Search for **Daytrip** in the plugin installer and click Install.

**Migrating from OfflineGPose:** This is the same plugin under a new name. Disable the old plugin before enabling Daytrip—your settings, favorites, and saved photo spots will carry over automatically.

## How to Use

The plugin UI is currently in Chinese only; English translations for the button labels are provided below.

1. Launch the game and wait on the title screen until the main menu appears.
2. Click 「从格里达尼亚开始」 (*Start from Gridania*), or 「选别的地图」 (*Choose another map*) to jump straight to a specific zone.
3. Move to your desired spot and click 「进入 GPose」 (*Enter GPose*). Click 「退出 GPose」 (*Leave GPose*) when done to reposition and shoot again.
4. Click 「关闭游戏」 (*Close the game*) when you're finished.

When you log in normally, Daytrip disables itself and hides its window automatically, reappearing only when you return to the title screen.

### Photographing Yourself and Friends

You spawn as a placeholder character. To photograph yourself or friends, open GPose, spawn an actor using [Brio](https://github.com/Etheirys/Brio), and then:

- **Yourself**: Apply a saved design from Glamourer.
- **Friends**: Load an MCDF file shared by them.

### The Seven Tabs

| Tab | Description |
|---|---|
| 地点 (*Places*) | Search, favorite, and browse recently visited maps. Click any card to travel |
| 地图 (*Map*) | Scroll to zoom, drag to pan, double-click to teleport. Can be popped out into a standalone window |
| 取景点 (*Photo spots*) | 「存下这里」 (*Save this spot*) records your facing, camera, and a thumbnail; Sightseeing Log vistas are listed below |
| 走位 (*Movement*) | Nudge forward, back, left, right, up, or down relative to facing; move up/down a floor; teleport by coordinates; boost run speed; toggle noclip |
| 氛围 (*Atmosphere*) | Drag the sky bar to set time, switch weather, toggle seasonal decorations, and control music |
| 场景 (*Scene*) | Toggle arenas, map versions, story-dependent layouts, floors, doors, and mechanisms (only options available for the current map are shown) |
| 宠物 (*Minions*) | Summon a minion and play its actions. Toggle 「重复」 (*Repeat*) to loop continuously |

Click the "–" button in the top-right corner to collapse the window into a compact bar. It collapses automatically upon entering GPose and restores when you leave.

## FAQ

<details>
<summary><b>Does it consume game time or connect to the servers?</b></summary>

No—it never logs in and uses zero game time. As soon as you click start, before loading anything, the plugin cuts off all network access for the entire game process. If the offline self-check fails, it aborts. The game remains offline until closed.

- Blocks traffic from both the game client and all plugins, including TCP, UDP, ping, and DNS lookups.
- Allows localhost (loopback) traffic only, such as Posegraph's local recognition backend.
- Existing connections opened prior to clicking start are not forcibly terminated, but no further data can be sent through them.
- Other applications (such as your browser or launcher) are unaffected.
- Do not disable Daytrip while in an offline session.
</details>

<details>
<summary><b>Why can't I log in right after using it?</b></summary>

The network block persists until the game closes, and the client has already loaded locally synthesized placeholder character data. Simply restart the game to log in normally.
</details>

<details>
<summary><b>Why are the maps completely empty?</b></summary>

NPCs, other players, and housing furnishings are sent by the server, so they do not appear offline. The same applies to certain server-controlled arena elements—such as the second-phase floor in the Shinryu encounter—which are absent from local map files.
</details>

<details>
<summary><b>Why don't zone lines work at map boundaries?</b></summary>

Zone transitions require a server response and would otherwise hang on a black screen, so they are disabled. Use the 地点 (*Places*) tab to switch maps instead.
</details>

<details>
<summary><b>How are weather and scene states handled?</b></summary>

- Duties load with their original weather and time. After changing them, click 「默认」 (*Default*) to revert.
- Some arenas only render properly under specific weather conditions; switching to those arenas updates the weather automatically.
- Weather options that cause overlapping or flickering geometry are filtered out.
- If a scene gets messy, click 「全部恢复」 (*Restore everything*) to reload the map cleanly.
- Labels in the 场景 (*Scene*) tab are translated from internal animation names; unrecognized entries are displayed as raw IDs.
</details>

<details>
<summary><b>Can I customize the background music?</b></summary>

Selecting the Starlight Celebration layout plays the game's built-in carol. In the 氛围 (*Atmosphere*) tab, clicking 「放自己的歌」 (*Play your own song*) opens a folder where you can drop `mp3`, `m4a`, `aac`, `flac`, `wav`, or `wma` files to play instead. Custom tracks bypass the game's volume controls (playing even if the game is muted) and can be toggled off on the same tab. You will need to re-add your tracks after a plugin update.
</details>

<details>
<summary><b>What if it crashes or gets stuck loading?</b></summary>

If a map fails to finish loading within 90 seconds, the plugin will time out and report an error so you can pick another map.

For other bugs, please open an [issue](https://github.com/extrant/Daytrip/issues) with the map name, what you clicked, and your latest log file:

```
%APPDATA%\XIVLauncherCN\pluginConfigs\Daytrip\offline_*.log
```

*(For the international launcher, replace `XIVLauncherCN` with `XIVLauncher`.)* Logs do not contain real character names or account information.
</details>

<details>
<summary><b>Why do other plugins show a character named 「离线拍照」?</b></summary>

That is Daytrip's placeholder character. Other plugins treat it as a logged-in character and may create a separate profile for it, leaving your actual characters untouched.
</details>

## Building

Requires the .NET 10 SDK and an existing Dalamud installation (automatically prioritizes `XIVLauncherCN` if present).

```
dotnet build Daytrip/Daytrip.csproj -c Release
```

The built package is output to `Daytrip/bin/Release/Daytrip/latest.zip`. Custom music files placed next to the DLL are excluded from the package.

## Credits

- [Dalamud](https://github.com/goatcorp/Dalamud) and [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)
- Research drew upon the source code of TitleEdit, Hyperborea, A Realm Recorded, and Brio to understand the relevant game internals

## License

[MIT](LICENSE). FINAL FANTASY XIV and all related assets are copyright © SQUARE ENIX. This project is not affiliated with SQUARE ENIX.
