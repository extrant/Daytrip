<p align="center"><img src="Daytrip/images/icon.png" width="128" alt="Daytrip"></p>

<h1 align="center">Daytrip</h1>

<p align="center"><a href="README.md">简体中文</a> | <b>English</b></p>

<p align="center">Walk into Eorzea and take photos straight from the title screen. No login, no game time used.</p>

![Walking into Lower La Noscea from the title screen](docs/screenshot.jpg)

A Dalamud plugin for FINAL FANTASY XIV. Press one button to enter the game world, walk to a spot you like, then open the game's own GPose. The game stays offline from that button press until you close it.

- **909 maps**: cities, fields, dungeons, trials, raids and housing. Click a photo card to go there.
- **Stand anywhere**: double-click the map to teleport, nudge yourself in any direction, remove invisible walls, walk through solid ones.
- **Choose the light**: change the time, the weather and the seasonal event decorations.
- **Duty arenas**: switch arenas, floors, doors and mechanisms. Each duty starts out the way it looks at the beginning.
- **Photo spots**: save your position, facing and camera and come back in one click. The 340 Sightseeing Log vistas are included.
- **Minions**: summon any of them and play their little actions.

> **This plugin is experimental and may crash.** After using it, you can't log in normally until you restart the game.
> It has only been tested on the Chinese client. Third-party plugins are not supported by the game's operators; use it at your own risk.

## Install

1. Open Dalamud Settings → Experimental → Custom Plugin Repositories, add this address and save:

   ```
   https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json
   ```

2. Search for **Daytrip** in the plugin installer and install it.

If you used OfflineGPose before: this is the same plugin under a new name. Disable the old one first, then enable this one. Your settings, favorites and photo spots move over automatically.

## How to use

The interface is in Chinese only, so the button labels are given below with their meaning.

1. Start the game and wait on the title screen until the menu appears.
2. Click 「从格里达尼亚开始」 (*Start from Gridania*), or 「选别的地图」 (*Choose another map*) to go straight somewhere else.
3. Walk to your spot and click 「进入 GPose」 (*Enter GPose*). When you're done, click 「退出 GPose」 (*Leave GPose*); you can move on and enter it again.
4. Click 「关闭游戏」 (*Close the game*) when you're finished.

When you log in normally, the plugin turns itself off and hides its window. It comes back when you return to the title screen.

### Photos of yourself and your friends

You start out as a placeholder character. To photograph yourself or a friend, enter GPose, add an actor with [Brio](https://github.com/Etheirys/Brio), then:

- **Yourself**: apply a design you saved in Glamourer.
- **A friend**: load the MCDF file they gave you.

### The seven tabs

| Tab | What it does |
|---|---|
| 地点 (*Places*) | Search, favorites and recently visited. Click a card to go there |
| 地图 (*Map*) | Scroll to zoom, drag to pan, double-click to teleport. Can pop out into its own window |
| 取景点 (*Photo spots*) | 「存下这里」 (*Save this spot*) remembers your facing and camera and takes a small picture. The Sightseeing Log vistas are listed below |
| 走位 (*Movement*) | Move forward, back, left, right, up or down relative to your character; one floor up or down; teleport by coordinates; run faster; walk through all walls |
| 氛围 (*Atmosphere*) | Drag the sky strip to set the time, change the weather, pick seasonal decorations, turn the music on or off |
| 场景 (*Scene*) | Switch arenas, map versions, story-dependent layouts, floors, doors and mechanisms. Only what the current map has is listed |
| 宠物 (*Minions*) | Summon a minion and click its actions. 「重复」 (*Repeat*) keeps the action going |

The "–" in the top right corner shrinks the window to a small bar. This happens by itself when you enter GPose, and the window comes back when you leave.

## FAQ

<details>
<summary><b>Does it use game time or connect to the servers?</b></summary>

It never logs in and uses no game time. After you press start and before anything else happens, the plugin takes the whole game process offline. If its own check fails, it doesn't go any further. The game stays offline until it is closed.

- This covers the game itself and every plugin: TCP, UDP, ping and DNS lookups.
- Only connections within your own computer are allowed, such as Posegraph's local recognition backend.
- Connections that were already open before you pressed the button aren't closed, but nothing more can be sent through them.
- Other programs, such as your browser and the launcher, are not affected.
- Don't disable this plugin while you're offline in the game world.
</details>

<details>
<summary><b>Why can't I log in right after using it?</b></summary>

The game stays offline until it is closed, and it is holding character data that was put together on your computer. Restart the game and everything is back to normal.
</details>

<details>
<summary><b>Why are the maps empty?</b></summary>

NPCs, other players and housing furniture are sent by the server, so they don't exist offline. The same goes for some arenas: the floor in the second half of the Shinryu fight, for example, isn't in the map files and can't be shown.
</details>

<details>
<summary><b>Why does nothing happen at the edge of a map?</b></summary>

Zone lines need an answer from the server and would leave you on a black screen, so they are all turned off. Use the 地点 (*Places*) tab to change maps.
</details>

<details>
<summary><b>How are the weather and scene chosen?</b></summary>

- Duties start with their original weather and time. If you change them, click the one marked 「默认」 (*Default*) to go back.
- Some arenas are only visible in a certain weather. Switching to one changes the weather too.
- Weather that makes arenas overlap and flicker isn't listed.
- If you've made a mess of a scene, click 「全部恢复」 (*Restore everything*) to load the map again.
- Names on the 场景 (*Scene*) tab are translated from animation names in the game files. Unknown ones are shown as numbers.
</details>

<details>
<summary><b>Can I change the opening music?</b></summary>

With the Starlight Celebration selected, the game's own carol plays. On the 氛围 (*Atmosphere*) tab, 「放自己的歌」 (*Play your own song*) opens a folder. Put an mp3, m4a, aac, flac, wav or wma file there and it plays instead. It ignores the game's volume settings, so you will hear it even when the game is muted. You can turn the music off on the same tab. After a plugin update you need to put the file there again.
</details>

<details>
<summary><b>What if it crashes or gets stuck?</b></summary>

If a map hasn't finished loading after a minute and a half, the plugin reports a failure and you can simply pick another one.

For anything else, please open an [issue](https://github.com/extrant/Daytrip/issues). Say which map you went to and what you clicked, and attach the latest log:

```
%APPDATA%\XIVLauncherCN\pluginConfigs\Daytrip\offline_*.log
```

On the international launcher the folder is `XIVLauncher` instead of `XIVLauncherCN`. Logs contain no real character names or account details.
</details>

<details>
<summary><b>Why do other plugins show a character called 「离线拍照」?</b></summary>

That's the placeholder character. Other plugins think you logged in with it and may save a separate configuration for it. Your own characters are not affected.
</details>

## Building

You need the .NET 10 SDK and an installed Dalamud. The one from the Chinese launcher, XIVLauncherCN, is used first if present.

```
dotnet build Daytrip/Daytrip.csproj -c Release
```

The package is written to `Daytrip/bin/Release/Daytrip/latest.zip`. Songs placed next to the dll are left out of it.

## Credits

- [Dalamud](https://github.com/goatcorp/Dalamud) and [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)
- The source code of TitleEdit, Hyperborea, A Realm Recorded and Brio was read during research to understand how the game works

## License

[MIT](LICENSE). FINAL FANTASY XIV and its assets are copyright of SQUARE ENIX. This project is not affiliated with SQUARE ENIX.
