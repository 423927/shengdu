# 声渡

把 Android 手机的媒体声音送到 Windows 电脑上播放。手机保留画面，电脑使用当前的音箱或耳机。两台设备连接同一个 Wi-Fi 或手机热点即可，无需 USB 调试。

| 端 | 版本 | 运行环境 |
| --- | --- | --- |
| 手机发送端 | 1.2.0 | Android 10 及以上 |
| 电脑接收端 | 1.2.1 | Windows 10 或 11 x64，.NET Framework 4.8 |

## 直接下载

[下载 Windows 免安装版](https://github.com/423927/shengdu/releases/latest/download/ShengDu-Windows-x64.exe) · [下载 Android 安装包](https://github.com/423927/shengdu/releases/latest/download/ShengDu-Android.apk) · [版本与校验值](https://github.com/423927/shengdu/releases/latest)

电脑端已内置手机安装包。只下载 Windows 版也可以，打开后点「安装手机端」即可扫码。Windows 程序未做代码签名，请从本仓库的 Releases 下载。

## 第一次连接

1. 电脑打开 `ShengDu-Windows-x64.exe`。手机直接下载安装上方 APK，或在可信局域网内点击电脑端「安装手机端」，扫码下载。二维码使用临时 HTTP 地址，关闭下载页或等待五分钟后失效。
2. 手机打开「开始串流」，按系统提示授权录音与共享。若系统询问范围，选择整个屏幕。
3. 对照两端的六位数字，匹配且确认为自己的电脑时，在手机上允许连接。
4. 播放一段允许内录的媒体。使用完毕后，点击手机通知或控制中心磁贴停止共享。

手机通过 Android AudioPlaybackCapture 读取允许采集的播放音频。系统会显示共享提示，应用不传输屏幕画面。通话、受保护内容或禁止内录的应用可能没有声音。可选的无障碍服务用于音量键联动，基本串流不需要开启。

## 连接与隐私

- 手机使用 TCP 和 UDP 端口 39186。请只在可信网络内使用，无需公网映射。首次配对后，两端会保存配对信息。换机或转让设备时，请先在两端忘记配对。
- 电脑在局域网内查找手机。实时通道中断时可切换到 TCP，网络恢复后会检测是否能切回 UDP。媒体声音可能在重连后继续从电脑播放。
- Windows 登录后在托盘启动是可选项。更改声音输出设备或断开连接后，请确认手机与电脑的音量。

## 从源码构建（可选）

在 Windows 上使用 PowerShell 7、JDK 21、Android SDK Platform 35、Build Tools 35.0.0 和 .NET Framework 4.8。将 `JAVA_HOME` 指向 JDK，`ANDROID_HOME` 指向 Android SDK。构建期间需要空闲的 R、S、T 三个盘符。

在仓库根目录依次运行，电脑端会嵌入刚生成的手机安装包。

```powershell
.\source\build-android.ps1
.\source\build-pc.ps1
```

输出位于 `build\stage`。首次构建会在 `signing` 下创建独立的 Android 签名和凭据，凭据由当前 Windows 账户保护。请妥善备份，不要提交或分享。只有使用相同签名才能覆盖安装已有版本。

## 源码和依赖

- [Android 发送端](source/android) 包含采集、传输、音量键联动和控制中心磁贴。
- [Windows 接收端](source/pc) 使用 WPF 和 WASAPI。二维码组件 QRCoder 1.10.0 随附 [MIT 许可及版权声明](source/pc/vendor/LICENSE.txt)，构建时校验 DLL 的 SHA-256。
- [图形资源](source/art) 包含 SVG 和渲染脚本。仓库已包含渲染结果，重新渲染时需要 Node.js 和 `@resvg/resvg-js` 2.6.2。
