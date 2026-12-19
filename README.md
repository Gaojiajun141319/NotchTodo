# NotchTodo · 刘海便签

把待办藏进屏幕边缘的那道“刘海”里：鼠标一碰，便签落下；用完了，它又安静地退回去。

- 离线识别中文时间（“明天下午3点”“半小时后”“下班”）并提醒
- 收起时可显示时钟、下一个提醒、滚动待办等 8 种内容
- 正在播放的音乐：歌词、波形、封面与播放控制
- Claude Code / Codex / 豆包权限请求可直接在刘海上允许或拒绝，回复完成时弹出提醒
- 主题可微调、导入导出；三档动效；随附 MiSans 字体（私有加载）

支持 Windows 7 SP1 / 10 / 11，需要 .NET Framework 4.8。

## 文档

- [使用说明](docs/使用说明.md)
- [功能介绍](docs/功能介绍.md)
- [版本说明](docs/版本说明.md)

## 构建

需要 .NET SDK 与 Inno Setup 6，在 Git Bash 中运行：

```bash
bash installer/build.sh
```

产物在 `dist/`：`NotchTodo-Setup-<版本>.exe`（安装包）和 `NotchTodo-<版本>-portable.zip`（便携版）。

## 许可

MIT © 2026 JiajunBaobao（嘉骏宝宝）。MiSans 字体版权归小米所有，许可见 `NotchTodo/Fonts/MiSans-License.txt`。
