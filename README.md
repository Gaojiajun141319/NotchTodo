<div align="center">

<img src="docs/images/hero.png" alt="NotchTodo 刘海便签">

# NotchTodo · 刘海便签

**把待办、音乐歌词与 AI 提醒，收进屏幕顶部的一道刘海。**

鼠标一碰，便签落下；用完了，它又安静地退回去。

[**⬇ 下载安装包**](https://github.com/Gaojiajun141319/NotchTodo/releases/latest/download/NotchTodo-Setup-1.1.13.exe) ·
[便携版 zip](https://github.com/Gaojiajun141319/NotchTodo/releases/latest/download/NotchTodo-1.1.13-portable.zip) ·
[所有版本](https://github.com/Gaojiajun141319/NotchTodo/releases)

Windows 7 SP1 / 10 / 11 · .NET Framework 4.8 · 本地存储 · MIT 开源

</div>

---

<img src="docs/images/features.png" alt="功能总览">

## ✨ 亮点

| | |
|---|---|
| **极简备忘** | 鼠标碰到刘海就展开，回车记下，勾选即完成，没有多余的按钮。 |
| **一句话设提醒** | 离线识别中文时间：“明天下午3点”“半小时后”“下班”，自动问你要不要设闹钟，可重复提醒。 |
| **地点提醒** | 在托盘添加常用地点和别名。输入「到三店取资料」即可关联地点，支持到达或离开时提醒。 |
| **彩虹跑马灯** | 到点时一圈流光绕着刘海转，不抢焦点也不会错过。 |
| **音乐与滚动歌词** | 歌名、歌词、进度、切歌都在刘海里，封面取色给刘海换上同色调。 |
| **AI 提醒 · 一键代点** | Claude Code / Codex / 豆包要权限时弹卡片，直接点允许或拒绝；Claude 的选择题直接点选项回答；回答完了也会告诉你。 |
| **高度自定义** | 主题、颜色、透明度、尺寸、圆角、字体、停靠位置、收起时显示的内容，实时预览，可导入导出。 |
| **轻巧流畅** | macOS 风格的弹簧动效，三档动效可选，老电脑也不卡。 |

<table>
<tr>
<td align="center"><img src="docs/images/hover.gif" width="100%"><br><sub>悬停展开</sub></td>
<td align="center"><img src="docs/images/check.gif" width="100%"><br><sub>勾选完成</sub></td>
</tr>
<tr>
<td colspan="2" align="center"><img src="docs/images/marquee.gif" width="60%"><br><sub>彩虹跑马灯提醒</sub></td>
</tr>
</table>

## 🤖 AI 在干活，刘海替你盯着

<img src="docs/images/ai.png" alt="AI 提醒">

- **Claude Code / Codex（命令行）**：通过官方 Hooks 接入，在设置里一键开启。
- **Codex 单选题（实验功能）** 在刘海上先选后提交。使用方法和限制见[使用说明](docs/使用说明.md)。
- **Claude 的选择题在刘海上答**：选项列成按钮，支持多选和一次多题；想自己写答案就交回终端。
- **Codex 桌面版 / 豆包桌面版**：读取窗口上的按钮来提醒和代点，不改它们的任何设置；你正看着它们的窗口时不打扰。
- 按钮文字支持模糊匹配，简繁中、英、日、韩、西、法、德、葡、俄语界面都能代点。

## 🎵 正在播放，就在刘海里

<img src="docs/images/music.png" alt="音乐与歌词">

支持 QQ音乐、网易云音乐、酷狗、酷我、Spotify 和系统媒体播放器。只识别已支持的播放器，聊天和办公应用的音频标题不会用于查询歌词。收起时可显示歌名或滚动歌词，展开是双栏播放页。

<sub>图中示例歌曲：Flower In A Hurricane（Grand Theft Auto VI），封面与歌词为演示用原创内容。</sub>

## 🎨 每一处，都按你的喜好

<img src="docs/images/custom.png" alt="自定义">

## ⚙️ 它是怎么工作的

<img src="docs/images/arch.png" alt="工作原理">

备忘录离线可用。默认每天访问 GitHub Releases 检查更新，仅在勾选后下载程序，不发送备忘内容。可在「设置 → 行为 → 软件更新」关闭自动检查。待办和设置以 JSON 存在程序目录的 `data\` 里，便携版拷走就能用。

## 软件更新

- 从 v1.1.6 开始，收起的刘海会穿插显示新版本。展开后点击首行正文查看版本说明，勾选以下载并重启，左滑跳过该版本。更新行独立于待办和历史记录。
- 可从托盘或「设置 → 行为」手动检查。旧版本需要手动升级一次。程序目录只读时请手动下载安装包。
- 自动升级只替换主程序，保留 data、字体和依赖。发布时需同时提供签名清单 update.json 和匹配的 NotchTodo.update.bin。若依赖发生变化，请使用完整安装包。分支项目独立发布时需替换更新源和验签公钥。

## ⚠️ 当前版本的限制

| 用不了 / 受限的功能 | 原因 |
| --- | --- |
| 网易云音乐：拖动进度条不能改变播放进度（只校准歌词） | 网易云没有向系统开放播放控制接口 |
| 网易云、QQ 音乐等：软件启动前已在播放的那首歌不显示进度 | 这些播放器只公开歌名，进度靠便签自己计时；把进度条拖到和播放器一致即可 |
| 浏览器里的播放不显示 | 有意排除，避免看视频、刷网页时被打扰 |
| 豆包、Codex 桌面版：只能处理**当前打开的对话**里的卡片 | 两者没有开放接口，只能读取窗口上正在显示的按钮 |
| Codex 普通单选题支持尝试代选，豆包提问只提醒 | Codex 必须触发提问钩子，并且当前对话卡片需要提供可识别的单选和提交控件。无法确认就留在原对话处理 |
| 代点按钮只认上面 10 种语言；其他语言只提醒、不代点 | 按按钮上的文字识别 |
| Windows 7：没有 AI 提醒；音乐只认网易云 / QQ / 酷狗 / 酷我；提醒用托盘气泡 | Claude Code、Codex 不支持 Win7；系统媒体控制和通知中心从 Win10 才有 |
| 不支持“每周一”这类按周循环的提醒 | 本版本尚未实现 |

## 📖 文档

- [使用说明](docs/使用说明.md)
- [功能介绍](docs/功能介绍.md)
- [版本说明](docs/版本说明.md)

## 🛠 构建

需要 .NET SDK 与 Inno Setup 6，在 Git Bash 中运行：

```bash
bash installer/build.sh
```

产物在 `dist/`：`NotchTodo-Setup-<版本>.exe`（安装包）和 `NotchTodo-<版本>-portable.zip`（便携版）。

## 📄 许可

MIT © 2026 JiajunBaobao（嘉骏宝宝）。MiSans 字体版权归小米所有，许可见 `NotchTodo/Fonts/MiSans-License.txt`。

欢迎 Star ⭐、提 Issue 和 PR。
