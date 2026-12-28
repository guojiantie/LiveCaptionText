# LiveCaptionText · Windows 11 实时字幕纯文字

LiveCaptionText 将 Windows 11 实时字幕显示为纯文字浮层。可以把字幕放在桌面上，也可以贴到双屏任务栏的空白区域。浮层没有字幕原窗口的边框、背景和设置按钮。

## 下载与使用

1. 下载并运行 [LiveCaptionText.exe](./LiveCaptionText.exe)。此版本适用于 Windows 11 x64。
2. 工具会复用已打开的 Windows 实时字幕，或在需要时自动启动它。首次使用 Windows 实时字幕时，按系统提示完成语言设置。原字幕窗口的位置应设为**浮动**。
3. 工具启动后立即显示字幕，应用图标位于系统托盘。按 **Win + T** 或单击托盘图标可显示或隐藏字幕。
4. 右键字幕文字或托盘图标即可调整设置。选择 **退出并关闭实时字幕** 会同时关闭纯文字浮层和 Windows 实时字幕。Win + T 和单击托盘图标只切换显示。

工具运行期间使用 Win + T 切换字幕，退出后 Windows 恢复这个快捷键的任务栏用途。

## 功能

| 功能 | 说明 |
| --- | --- |
| 显示位置 | 浮动窗口，或 Windows 屏幕 1、屏幕 2 的任务栏左侧与右侧。 |
| 字幕样式 | 选择已安装字体，设置 12–48 px 字号、1–6 行、300–1500 px 字幕宽度和 10%–100% 不透明度。 |
| 字幕滚动 | 文字从固定左边缘向右续写。超出显示行数时，移除最旧的一整行。 |
| 本次字幕 TXT | 从托盘或字幕菜单选择 **打开本次字幕（TXT）**，导出并打开从启动到当前的识别文本。再次选择时刷新同一个文件。 |
| 离线查词 | 按住 Shift 悬停英文单词，或单击鼠标中键查看中文释义。中键弹窗优先显示在字幕上方，上方空间不足时改在下方，保留约 5 秒。 |
| 媒体控制 | 左键单击字幕文字，向 Windows 发送媒体播放／暂停键。播放软件需要支持系统媒体键。 |
| 保持置顶 | 默认开启。任务栏盖住字幕时，工具恢复浮层的层级，焦点留在当前窗口。 |
| 保存设置 | 更改后写入当前用户配置。下次启动恢复位置、行数、字体、字号、宽度、不透明度和置顶状态。 |

任务栏模式是一层独立的透明浮层。工具会避开任务栏按钮，并根据空白区域和任务栏高度调整实际宽度、字号和行数。如果目标任务栏没有足够的空间，字幕暂时隐藏，仍可通过通知区域切回浮动模式。

## 工作原理

程序通过 Windows UI Automation 读取实时字幕窗口的正文，再用 WPF 绘制字幕。透明度应用在文字浮层上，原字幕窗口的透明度变化不会影响浮层。运行期间原字幕窗口临时移到屏幕外，原任务栏按钮也会隐藏。正常退出时，工具会向 Windows 实时字幕窗口发送关闭请求。程序使用 Windows 的实时字幕引擎，无需在工具里选择音频设备。

设置保存在 `%LOCALAPPDATA%\LiveCaptionText\settings.ini`。需要调整系统字幕语言时，先退出纯文字工具，再按 **Win + Ctrl + L** 打开 Windows 实时字幕的设置。

## 从源码构建

在 Windows 11 x64 上，用 PowerShell 运行以下命令。构建脚本使用系统自带的 .NET Framework C# 编译器和 WPF 程序集。

```powershell
./build.ps1
```

生成的文件位于 `build/LiveCaptionText.exe`。

- [LiveCaptionText.cs](./LiveCaptionText.cs) 包含界面、字幕读取、任务栏布局和设置保存。
- [LiveCaptionOpacity.cs](./LiveCaptionOpacity.cs) 提供查找原字幕窗口所用的 Win32 代码。
- [LiveCaptionText.ico](./LiveCaptionText.ico) 是嵌入 EXE 的应用图标。
- [CaptionWordLookup.cs](./CaptionWordLookup.cs) 实现悬停查词。离线词库来自 [ECDICT](https://github.com/skywind3000/ECDICT)，许可见 [ECDICT-LICENSE.txt](./ECDICT-LICENSE.txt)。
- [SHA256SUMS.txt](./SHA256SUMS.txt) 提供随仓库分发的 EXE 校验值。
