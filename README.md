<div align="center">

  <h1>EdgeTTS.Dalamud</h1>
  <h5>提供云端自然语音合成与本地低延迟朗读的文本转语音插件</h5>
  <img src="EdgeTTS.Dalamud/Assets/icon.png" alt="EdgeTTS.Dalamud Logo" width="180" />

<p>
  <a href="https://github.com/AtmoOmen/EdgeTTS.Dalamud/releases"><img alt="Latest Release" src="https://img.shields.io/github/v/release/AtmoOmen/EdgeTTS.Dalamud?display_name=release&label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC&style=for-the-badge" /></a>
  <a href="https://github.com/AtmoOmen/EdgeTTS.Dalamud/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/AtmoOmen/EdgeTTS.Dalamud/total?label=%E7%B4%AF%E8%AE%A1%E4%B8%8B%E8%BD%BD&style=for-the-badge" /></a>
  <a href="https://discord.gg/MDvv8Ejntw"><img alt="Discord" src="https://img.shields.io/badge/Discord-5865F2?logo=discord&logoColor=white&style=for-the-badge" /></a>
</p>

</div>

## 核心特色

- **双引擎自由切换**：同时支持微软 Edge 云端自然语音（`EdgeTTS`）与轻量级离线中文引擎（`绿豆 TTS`），前者音质自然、语种丰富，后者内嵌仅89 KB 模型、零网络依赖且响应极快，可按需一键切换。
- **海量音色与实时变声**：云端模式内置完整多语言音色库，支持按名称、地区与性别即时检索，并可从微软服务器在线刷新列表；本地绿豆模式提供9种实时变声预设（原声、大叔、小朋友、小精灵、机器人、戏精、冻僵了、一群绿豆、战术对讲机）。
- **本地磁盘缓存与自动重试**：云端合成内置基于内容哈希的 MP3 磁盘缓存与分段锁并发控制，重复文本播报零延迟；遇到瞬态网络波动自动重试，并支持自定义合成超时时间。
- **完善的网络代理支持**：支持配置 `HTTP`、`HTTPS`、`SOCKS4`、`SOCKS4A` 与 `SOCKS5` 代理，同时作用于云端语音合成与音色列表拉取。
- **精细化播报控制**：支持独立调节语速、音高与音量，自由选择系统音频输出设备，并内置可扩展的同音字/发音替换表，方便修正专有名词读音。
- **开箱即用的 IPC 服务**：对外提供同步/异步朗读、预合成与停止播放接口，支持单次调用临时覆盖语速、音高与音量，便于其他插件无缝接入。
- **现代化多语言界面**：内置合成测试、音色浏览与参数设置三栏视图，自动匹配游戏客户端语言并提供7种界面语言（简/繁中文、英语、日语、韩语、德语、法语）。

## 下载使用

1. 打开 **Dalamud 插件 - 插件仓库** 页面，填入以下仓库链接并保存：
   ```text
   https://plugins.atmoomen.top/pluginmaster.json
   ```
2. 搜索并安装 `EdgeTTS.Dalamud`。
3. 使用 `/edgetts` 打开设置界面，或直接附带文本进行朗读。

## 常用指令

| 指令 | 说明 |
| --- | --- |
| `/edgetts` | 开关主设置界面 |
| `/edgetts <文本>` | 使用当前配置朗读指定文本 |
| `/edgetts speak <文本>` | 显式朗读指定文本（适用于朗读以 `stop` 或 `speak` 开头的文本） |
| `/edgetts stop` | 立即停止当前播报并取消正在进行的合成任务 |

## 架构概览

项目基于 `.NET 10`（`net10.0-windows`），将插件宿主与语音合成引擎解耦，便于独立维护与复用：

| 模块 | 职责 |
| --- | --- |
| `EdgeTTS.Dalamud` | Dalamud 插件宿主、配置持久化、指令处理、IPC 提供者、多语言本地化与 ImGui 图形界面 |
| `EdgeTTS` | 面向 .NET（Windows）的微软 Edge 云端语音合成类库，涵盖 WebSocket 协议、磁盘缓存、音色目录管理与音频播放 |
| `LvdouTTS` | 纯本地离线中文语音合成引擎，内嵌约89 KB 的 `lvdou-89kb.lvd` 声学模型，提供拼音前端、实时变声预设与 PCM 播放 |

## IPC 接口概览

所有对外接口均以 `EdgeTTS.` 为前缀，支持其他 Dalamud 插件直接调用：

| 接口 | 签名 | 说明 |
| --- | --- | --- |
| `EdgeTTS.Speak` | `Action<string>` | 使用当前插件配置朗读文本 |
| `EdgeTTS.SpeakWithOptions` | `Action<string, object?, object?, object?>` | 朗读文本并可选覆盖语速（`1–200`）、音高（`1–200`）、音量（`0–100`） |
| `EdgeTTS.SpeakAsync` | `Func<string, CancellationToken, Task>` | 异步朗读文本，支持取消令牌 |
| `EdgeTTS.SpeakWithOptionsAsync` | `Func<string, object?, object?, object?, CancellationToken, Task>` | 带可选参数覆盖的异步朗读 |
| `EdgeTTS.Synthesize` | `Action<string>` | 后台预合成并缓存指定文本（绿豆模式下执行本地模型预热） |
| `EdgeTTS.SynthesizeWithOptions` | `Action<string, object?, object?, object?>` | 带可选参数覆盖的后台预合成 |
| `EdgeTTS.SynthesizeAsync` | `Func<string, CancellationToken, Task>` | 异步预合成指定文本 |
| `EdgeTTS.SynthesizeWithOptionsAsync` | `Func<string, object?, object?, object?, CancellationToken, Task>` | 带可选参数覆盖的异步预合成 |
| `EdgeTTS.Stop` | `Action` | 立即停止当前播报并取消所有进行中的合成任务 |

参数覆盖说明：带 `WithOptions` 的接口接受 `int?` 形式的 `(speed, pitch, volume)`，传入 `null` 时自动沿用插件当前配置。具体注册方式与签名以 [PluginIPC.cs](EdgeTTS.Dalamud/PluginIPC.cs) 为准。

## 许可证

- 本项目源码采用 [MIT License](LICENSE) 开源许可协议。
- 内嵌的本地中文语音模型（`LvdouTTS/Assets/lvdou-89kb.lvd`）基于标贝 BZNSYP（CSMSC）语料训练，仅限非商业用途；详细授权与来源声明请参阅 [MODEL_LICENSE.md](LvdouTTS/MODEL_LICENSE.md)。

## 致谢

- [ACT.FoxTTS](https://github.com/Noisyfox/ACT.FoxTTS)：为 `EdgeTTS` 提供核心协议与实现思路来源。
- [NAudio](https://github.com/naudio/NAudio)：提供 Windows 音频设备枚举与音频播放能力。
- [ToolGood.Words.Pinyin](https://github.com/toolgood/ToolGood.Words)：为本地中文语音前端提供汉字转拼音支持。

## 免责声明

- 本项目为第三方工具，与 `SQUARE ENIX`、`盛趣游戏` 及 `Microsoft` 均无附属关系。
- 使用任何第三方工具都可能伴随潜在风险，请自行评估并承担后果。
- 项目以社区维护为主，不承诺对所有环境、所有外部服务异常都提供即时支持。

---

<div align="center">
  <sub>Final Fantasy XIV © SQUARE ENIX CO., LTD. / 盛趣游戏。<br />本项目仅为社区维护的第三方工具</sub>
</div>
