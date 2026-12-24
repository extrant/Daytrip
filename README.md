<p align="center"><img src="Daytrip/images/icon.png" width="128" alt="Daytrip"></p>

<h1 align="center">Daytrip · 一日游</h1>

<p align="center">停在标题界面，不登录、不耗点卡，直接走进艾欧泽亚取景拍照。</p>

![在标题界面走进拉诺西亚低地](docs/screenshot.jpg)

FINAL FANTASY XIV 的 Dalamud 插件。点一下按钮就进入游戏世界，走到喜欢的地方，再打开游戏自己的 GPose。从点下按钮到关闭游戏，全程断网。

- **909 张地图**：城市、野外、迷宫、讨伐战、大型任务、房屋，点照片卡片就去。
- **到处都能站**：小地图双击传送、前后左右上下挪位、去掉空气墙、穿墙。
- **光线随你定**：时间、天气、季节活动的街道布置，都能直接换。
- **副本场景**：切换场地、地板、门和机关，进图时已经是开场的样子。
- **取景点**：存下位置、朝向和镜头，一键回来；另外带探索笔记的 340 个风景点。
- **宠物**：叫出任何一只，点它的小动作。

> **这是实验插件，可能会崩。** 用过之后，这一次启动不能再正常登录，想上线请先重开游戏。
> 目前只在国服客户端上测试过。第三方插件不受游戏官方支持，请自行承担风险。

## 安装

1. 打开 Dalamud 设置 → 实验性 → 自定义插件仓库，加上这个地址并保存：

   ```
   https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json
   ```

2. 在插件安装器里搜索 **Daytrip**，点安装。

以前用过 OfflineGPose 的：这是同一个插件改了名字。先停用旧的再启用这个，设置、收藏和取景点会自动搬过来。

## 怎么用

1. 启动游戏，停在标题界面，等菜单出来。
2. 点「从格里达尼亚开始」，或者点「选别的地图」直接去想去的地方。
3. 走到取景的位置，点「进入 GPose」。拍完点「退出 GPose」，可以换地方再进。
4. 用完点「关闭游戏」。

正常登录时插件自动停用，窗口不显示，回到标题界面才再出现。

### 拍自己和朋友

刚进去时用的是一个占位角色。要拍自己或朋友，进 GPose 后用 [Brio](https://github.com/Etheirys/Brio) 增加实体，然后：

- **自己**：套上 Glamourer 里存好的设计；
- **朋友**：加载对方给你的 MCDF 文件。

### 七个页面

| 页 | 做什么 |
|---|---|
| 地点 | 搜索、收藏、看最近去过的，点卡片就去 |
| 地图 | 滚轮放大，拖动查看，双击传送；可以单独弹成一个窗口 |
| 取景点 | 「存下这里」会记住朝向和镜头，并拍一张小图；下面是探索笔记的风景点 |
| 走位 | 按角色面向前后左右、上下挪一段；上一层 / 下一层；按坐标传送；跑步加速；穿过所有墙 |
| 氛围 | 拖天空色带定时间，换天气，选季节活动布置，开关音乐 |
| 场景 | 换场地、场景版本、随剧情变化的布置，以及地板、门、机关。这张地图没有的就不列 |
| 宠物 | 叫出宠物，点它的动作；「重复」会一直做 |

右上角的「–」把窗口缩成小条。进 GPose 时会自动缩小，退出后恢复。

## 常见问题

<details>
<summary><b>会不会扣点卡、会不会连服务器？</b></summary>

不会登录，也不会耗点卡。点下开始之后、动任何东西之前，插件先把整个游戏进程断网，自检不过就不进入，一直断到游戏关闭。

- 拦的是游戏本体和所有插件，包括 TCP、UDP、ping 和域名查询。
- 只放行本机回环，例如 Posegraph 的本机识别后端。
- 点按钮之前已经连着的连接不会被断开，但不能再往外发数据。
- 管不到别的进程，例如浏览器和启动器。
- 离线期间不要停用这个插件。
</details>

<details>
<summary><b>为什么用完不能直接登录？</b></summary>

断网会保持到游戏关闭，而且游戏里已经放了本机拼出来的角色数据。重开游戏就恢复正常。
</details>

<details>
<summary><b>地图里为什么没有人？</b></summary>

NPC、其他玩家、房屋里的家具都由服务器发送，离线时没有。有些战斗场地也是这样，比如神龙后半场的地板，地图文件里没有，所以看不到。
</details>

<details>
<summary><b>为什么走到地图边界不会换图？</b></summary>

过图线需要服务器响应，离线走上去会黑屏，所以全部关掉了。换地图用「地点」页。
</details>

<details>
<summary><b>天气和场景是怎么定的？</b></summary>

- 副本进去就是它原来的天气和时间。换过以后，点标着「默认」的那个就能回去。
- 有的场地要配特定天气才看得到，切换场地时会一起换好。
- 会让场地叠在一起闪的天气不会列出来。
- 场景改乱了就点「全部恢复」，会重新载入这张地图。
- 「场景」页的名字是按游戏文件里的动画名翻译的，认不出来的写成编号。
</details>

<details>
<summary><b>开场的音乐能换吗？</b></summary>

选了星芒节会播放游戏自带的合唱。在「氛围」页点「放自己的歌」会打开文件夹，把 mp3、m4a、aac、flac、wav 或 wma 放进去，就改放你自己的歌。它不走游戏的音量设置，游戏静音时也会响。同一页可以关掉音乐。插件更新后要重新放一次。
</details>

<details>
<summary><b>崩了或者卡住怎么办？</b></summary>

某张地图一分半还没载入完会报失败，可以直接换一张。

其他问题请到 [Issues](https://github.com/extrant/Daytrip/issues) 反馈，说明去了哪张地图、点了什么，并附上最新的日志：

```
%APPDATA%\XIVLauncherCN\pluginConfigs\Daytrip\offline_*.log
```

日志不含真实角色名和账号信息。
</details>

<details>
<summary><b>其他插件里多出来一个叫「离线拍照」的角色？</b></summary>

那是占位角色。其他插件会当作你登录了它，可能会给它单独存一份配置，不影响你自己的角色。
</details>

## 编译

需要 .NET 10 SDK 和装好的 Dalamud（优先用国服 XIVLauncherCN 的）。

```
dotnet build Daytrip/Daytrip.csproj -c Release
```

安装包在 `Daytrip/bin/Release/Daytrip/latest.zip`。放在 dll 旁边的歌不会被打进安装包。

## 致谢

- [Dalamud](https://github.com/goatcorp/Dalamud) 和 [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)
- 调研时读过 TitleEdit、Hyperborea、A Realm Recorded 和 Brio 的源码，从中了解了游戏的相关机制

## English

Daytrip lets you walk around the game world and take GPose photos straight from the title screen, without logging in and fully offline. 909 maps, with control over time, weather, seasonal decorations and duty arenas, plus saved photo spots and minions.

Install: add `https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json` as a custom plugin repository in Dalamud, then search for **Daytrip**.

This is experimental and may crash. After using it, restart the game before logging in normally. The interface is in Chinese, and it has only been tested on the Chinese client.

## 许可证

[MIT](LICENSE)。FINAL FANTASY XIV 及其素材的版权属于 SQUARE ENIX，本项目与其无关。
