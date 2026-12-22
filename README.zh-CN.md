<p align="center"><img src="assets/brand/logo-mark.svg" width="88" alt="NoiseTrace"></p>
<h1 align="center">NoiseTrace</h1>
<p align="center"><b>听见异响，追踪来源。</b><br>找出电脑里的啸叫、滋滋声、嗡鸣或滴答声来自哪里。</p>
<p align="center"><a href="README.md">English</a> | 简体中文</p>

NoiseTrace 通过麦克风或手机监听电脑的声音，同时读取硬件传感器，帮你判断声音是随显卡、风扇、充电器变化，还是与电脑根本无关。

**v0.12.0 是首个公开测试版。** 核心分析在本地运行，不需要账号，不收集使用统计，也不会自动上传私人录音。可选的手机收音功能只向你在局域网内配对的电脑发送音频。

![启动游戏后，啸叫与显卡功耗同时出现（模拟数据）](docs/images/demo.gif)
<p align="center"><sub>演示模式：紫色横条表示正在显示模拟数据。</sub></p>

![NoiseTrace Windows 实机界面：实时频谱与硬件读数（模拟数据）](docs/images/live.zh-CN.png)
<p align="center"><sub>软件实际界面，画面中的音频信号和硬件读数是模拟数据。</sub></p>

## 功能

- **实时监测**：波形、频谱、瀑布图、频段电平和硬件读数，瀑布图与硬件曲线的时间对齐。
- **录制**：声音测量与传感器读数使用同一个时钟，可以标记“启动游戏”等事件。只有你主动选择时才会保存声音本身。
- **引导式检测**：电流声、显卡啸叫、笔记本充电、风扇、周期性异响、游戏运行，以及自定义对比。按提示操作即可，NoiseTrace 会重复对比并给出结果。
- **分析声音和视频文件**：把手机录的文件拖进窗口即可（WAV、MP3、FLAC、M4A、MP4 等）。可以看出是什么样的声音、哪些频率突出、何时出现，还能对比其中两个片段。
- **可以核对的结果**：每项发现都会列出测量依据、可能的来源、尚未排除的情况和下一步建议。不编造故障概率，证据不足时会直接说无法判断。
- **正常声音与异常声音分开判断**：每个结果都会说明声音是正常运行声音、值得观察还是疑似异常。听得到不等于有故障。
- **硬件验证**：一键检查麦克风、传感器、保存功能和手机在这台电脑上能否正常使用，并给出原因和解决办法。愿意帮忙的话，可以把不含录音和个人信息的验证包交给开发者。
- **手机当无线麦克风**：用轻量的安卓应用，或直接用手机浏览器，扫描二维码即可连接。应用还可以单独录音和查看频谱。
- **声学地图**：在机箱周围多个位置测量，看哪里最响。
- **历史与报告**：回放、对比，可导出 HTML、PDF、CSV、JSON、PNG、WAV 或 NoiseTrace 文件，并可隐藏名称和硬件信息。
- 支持简体中文和英文、深色和浅色主题。

| 引导式检测的结果 | 声学地图 |
|---|---|
| ![带有测量依据和下一步建议的结果（模拟数据）](docs/images/result.zh-CN.png) | ![在机箱示意图上显示最响的位置（模拟数据）](docs/images/map.zh-CN.png) |

![硬件验证的结果（模拟数据）](docs/images/validation.zh-CN.png)
<p align="center"><sub>硬件验证的结果页：没能检查的项目单独列出，不算通过。画面来自演示模式。</sub></p>

![安卓应用：首页、发送声音、录音列表（人工测试信号）](docs/images/phone.zh-CN.png)
<p align="center"><sub>安卓应用在模拟器中的画面，使用人工测试信号。</sub></p>

## 下载与运行

需要 64 位的 Windows 10（1809 或更高版本）或 Windows 11，无需另外安装 .NET。

[查看 v0.12.0 预发布和 SHA-256 校验值](https://github.com/junwei102606-maker/NoiseTrace/releases/tag/v0.12.0)。本次仅公开 [Android 客户端源码](android/README.md)，不发布开发签名 APK。

| 文件 | 用途 |
|---|---|
| `NoiseTrace-Setup-win-x64.exe` | 安装程序，只为当前用户安装，不需要管理员权限 |
| `NoiseTrace-Portable-win-x64.zip` | 解压后运行 `NoiseTrace.exe`，数据保存在同一文件夹中 |

**这些文件没有代码签名。** Windows SmartScreen 可能提示发布者未知，智能应用控制可能会阻止运行。你可以核对 SHA-256 校验值，或自行编译。

手边没有麦克风？选择**体验演示**，用模拟电脑了解全部功能。

## 怎样得到有用的结果

1. 使用可以放在离异响 10 至 20 厘米处的麦克风，或者用手机。耳麦通常会滤掉持续的噪声。
2. 关闭麦克风的降噪和自动增益。NoiseTrace 发现它们时会提醒你。
3. 先做引导式检测。重复对比比长时间录制更有价值。

## 它做不到什么

- **它显示的是关联，不是因果。** 声音随显卡功耗变化，说明与显卡有关，但不能证明是哪个元件发出的。
- **文件说明不了硬件。** 没有同一时刻的硬件读数时，NoiseTrace 只描述声音，不会点名任何部件。
- **它也会出错。** 结果仅供辅助排查，不是故障诊断。[测试报告](TEST_REPORT.md)区分了模拟、混合测试和真实设备验证，目前还没有真实场景的准确率结论。
- **音量是相对值（dBFS）。** 麦克风没有经过校准，因此不提供声压级（dB SPL）。
- **部分传感器需要驱动。** 只有你自行安装了 [PawnIO](https://pawnio.eu) 并以管理员身份运行时，才能读取处理器温度和主板风扇转速。NoiseTrace 不会安装驱动。读不到的数据会显示为“不可用”并说明原因。
- 它只读取传感器，不会更改风扇转速、电压或功耗限制，也不带压力测试。

尚未在真实设备上验证的内容见 [KNOWN_ISSUES.md](KNOWN_ISSUES.md)。

## 编译

```powershell
.\build\bootstrap.ps1   # 仅在没有安装 .NET 10 SDK 时需要
.\build.ps1
.\test.ps1
.\package.ps1           # 全部发布文件（需要 Inno Setup 6.5 或更高版本；没有安卓 SDK 时加 -SkipAndroid）
```

安卓应用见 [android/README.md](android/README.md)，诊断效果的测量方法见 [evaluation/README.md](evaluation/README.md)。

代码结构见 [ARCHITECTURE.md](ARCHITECTURE.md)，参与方式见 [CONTRIBUTING.md](CONTRIBUTING.md)。特别欢迎提供真实硬件上的测试结果：[最少只需点一次](docs/REAL_DEVICE_TEST.zh-CN.md)。

## 欢迎提交兼容性反馈

打开**硬件验证 → 快速验证**一键检查。保存 `.ntverify` 验证包之前，先看隐私预览。即使某项无法运行，也欢迎反馈。请在公开 Issue 里只贴脱敏摘要，不要上传私人录音、可识别的设备信息或其他敏感内容。详见[真实设备验证指南](docs/REAL_DEVICE_TEST.zh-CN.md)、[模拟验证包](samples/verification/README.md)和[安全策略](SECURITY.md)。真实麦克风和真实手机仍需进一步验证。

## 许可证

[MIT](LICENSE)。第三方组件保留各自的许可证：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
