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

- **双引擎自由切换**：同时支持微软 Edge 云端自然语音（`EdgeTTS`）与轻量级离线中文引擎（`绿豆 TTS`），前者音质自然、语种丰富，后者内嵌仅89 KB 声学模型与10 KB 上下文 G2P 模型、零网络依赖且响应极快，并支持非中文文本自动回退到 EdgeTTS。
- **混合中文 G2P 与精确变调**：本地前端结合 `lvdou-g2p.zg2u` 上下文多音字模型与 `ToolGood.Words.Pinyin` 全字表词组补全，内置“地”名词/助词仲裁与原字感知“一/不”变调、三声连读韵律变调、日期/时间/版本号/分数/范围文本规范化。
- **多种播报并发模式与 WASAPI 输出**：支持打断当前（默认）、排队顺序与并发叠加三种模式；统一基于 WASAPI 共享模式与稳定 `MMDevice.ID` 标识输出设备，非阻塞缓冲流式播放绿豆分句音频。
- **海量音色与实时变声**：云端模式内置完整多语言音色库，支持按名称、地区与性别即时检索，并可从微软服务器在线刷新列表；本地绿豆模式提供9种实时变声预设（原声、大叔、小朋友、小精灵、机器人、戏精、冻僵了、一群绿豆、战术对讲机）。
- **分层缓存与自动治理**：云端合成内置基于内容哈希的 MP3 磁盘缓存、容量上限与 TTL 自动清理；本地绿豆引擎内置内存 LRU PCM 缓存，重复播报零计算。
- **分层发音词典与实时预览**：拆分内置 FF14 专名/职业缩写词典（可开关）与用户自定义规则（单遍最长匹配，支持“文本替换”和绿豆专属“拼音覆写”两种类型），合成页实时预览实际引擎、替换结果与绿豆拼音串。
- **完善的网络代理支持**：支持配置 `HTTP`、`HTTPS`、`SOCKS4`、`SOCKS4A` 与 `SOCKS5` 代理，同时作用于云端语音合成与音色列表拉取。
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
| `EdgeTTS.Dalamud` | Dalamud 插件宿主、统一 WASAPI 播放与并发调度、分层文本预处理与 FF14 词典、配置持久化、IPC、多语言本地化与 ImGui 界面 |
| `EdgeTTS` | 纯合成类库（无播放依赖），涵盖 WebSocket/SSML 协议、长文本分块、指数退避重试、带 TTL/容量清理的磁盘缓存与音色目录管理 |
| `LvdouTTS` | 纯本地离线中文合成类库（无播放依赖），内嵌89 KB `lvdou-89kb.lvd` 声学模型与10 KB `lvdou-g2p.zg2u` 上下文 G2P 模型，提供混合 G2P、原字变调与内存 LRU PCM 缓存 |

## IPC 接口概览

所有对外接口均以 `EdgeTTS.` 为前缀，支持其他 Dalamud 插件直接调用：

| 接口 | 签名 | 说明 |
| --- | --- | --- |
| `EdgeTTS.Speak` | `Action<string>` | 使用当前插件配置朗读文本 |
| `EdgeTTS.SpeakWithOptions` | `Action<string, object?, object?, object?>` | 朗读文本并可选覆盖语速（`1–200`）、音高（`1–200`）、音量（`0–100`） |
| `EdgeTTS.SpeakAsync` | `Func<string, CancellationToken, Task>` | 异步朗读文本，支持取消令牌 |
| `EdgeTTS.SpeakWithOptionsAsync` | `Func<string, object?, object?, object?, CancellationToken, Task>` | 带可选参数覆盖的异步朗读 |
| `EdgeTTS.Synthesize` | `Action<string>` | 后台预合成并缓存指定文本（EdgeTTS 写盘缓存，绿豆写内存 LRU 缓存） |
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
- [ToolGood.Words.Pinyin](https://github.com/toolgood/ToolGood.Words)：为本地中文语音前端提供全字表补全与词组拼音支持。
- [zhima-tts](https://github.com/di404/zhima-tts) / [lvdou-tts](https://github.com/di404/lvdou-tts)：提供本地声学模型与上下文 G2P 模型（`lvdou-g2p.zg2u`）。

## 免责声明

- 本项目为第三方工具，与 `SQUARE ENIX`、`盛趣游戏` 及 `Microsoft` 均无附属关系。
- 使用任何第三方工具都可能伴随潜在风险，请自行评估并承担后果。
- 项目以社区维护为主，不承诺对所有环境、所有外部服务异常都提供即时支持。

---

<div align="center">
  <sub>Final Fantasy XIV © SQUARE ENIX CO., LTD. / 盛趣游戏。<br />本项目仅为社区维护的第三方工具</sub>
</div>
