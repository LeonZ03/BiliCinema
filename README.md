# BiliCinema

<img src="src/DownKyi.Desktop/Resources/bilicinema-mark.png" alt="BiliCinema 标志" width="96" />

BiliCinema 提供 Windows 桌面端和 Android 客户端，可以播放哔哩哔哩视频、与好友同步观影。Windows 下载功能基于 [DownKyi Core](https://github.com/crazysmile-PhD/downkyicore)。每个房间最多 **5 人（1 位房主 + 4 位访客）**，房间服务运行在 Cloudflare。

支持 **多人在各自电脑上登录同一个 B 站账号**，进入同一房间同步观看，也可以各自使用不同账号。

## 下载

前往 [GitHub Releases](https://github.com/LeonZ03/BiliCinema/releases)，下载最新版本中的 `BiliCinema-<版本>-win-x64.exe`，保存到电脑后双击运行。程序以 Windows x64 单文件形式发布，不需要另外安装 .NET。播放视频需要安装 Microsoft Edge WebView2 Runtime；大多数 Windows 电脑已自带该组件。

首次启动需要解压内置组件，请稍候；登录和下载数据默认保存在 `%APPDATA%\DownKyi`。

Android 8 及以上设备下载同一 Release 的 `BiliCinema-<版本>-android-universal.apk`，使用系统安装器安装。安卓端采用原生界面与 Media3 播放，需要官方授权的受保护影片由内嵌官方播放器处理；提供观影、房间和聊天，不包含视频下载。支持范围、内容权限及设备验收见 [Android 说明](android/README.md)。

Windows 从本仓库 Release 检查更新，下载并校验后保存任务、退出和替换程序，保留旧版以供恢复。Android 1.6.13 起从 BiliCinema 的 Cloudflare 域名检查和下载更新，不依赖 GitHub 网络；校验安装包和签名后打开系统安装器，需要用户确认安装。更新失败会保留现有版本。Windows 1.5.0 及更早版本需手动升级；更早的 Android 可下载新版 APK 覆盖安装，保留原签名和本机数据。

## 快速开始

1. **登录**：打开“账号”页，用哔哩哔哩 App 扫描页面上的二维码并确认。也可以点“复制二维码”，把图片私下发给可信任的协助者扫码。
2. **播放视频**：打开“观影房间”页，粘贴 B 站番剧、电影或普通视频链接，也可直接粘贴带标题的网页分享文字。软件提取有效链接并保留分 P 参数。解析完成后即可在视频内操作；不创建房间也可以单人观看。
3. **邀请一起观看**：播放页点击“创建房间”，把同一个固定域名邀请链接发给最多 4 位好友。Windows 和 Android 都直接连接云端房间，可以先建空房再选片；不需要常开电脑或启动 Tunnel。房主离线超过重连窗口后房间会结束。
4. **同步与聊天**：房主控制选片、选集、播放、暂停、跳转和倍速，所有访客跟随。解析后自动同步实际进度；点击 **↻** 图标可检查播放器，在房间内还会手动同步进度。单人观看时也可使用。每个人各自从 B 站播放，画质和音量各自设置。
5. **下载影片**：打开“下载影片”页，解析视频或番剧后选择可用的清晰度、编码和音质，再添加下载任务。页面会显示预计大小；下载功能沿用 DownKyi 的下载器和断点续传能力。
   Windows 多分 P 视频可用[后台补集](docs/download-repair.md)检查已有文件并补齐缺集，也能从命令行无窗口运行。
   Windows 多分 P 视频可用[后台补集](docs/download-repair.md)检查已有文件并补齐缺集，也能从命令行无窗口运行。

更详细的操作方式、加入房间后的播放行为和同步说明见[观影使用说明](docs/watch-together.md)。

## 观看与聊天

- **F** 进入或退出全屏，**D** 开关本机弹幕；房主和访客各自设置弹幕，互不影响。聊天输入期间暂停播放快捷键。
- Windows 单按 **Alt** 可呼出或收起聊天，打开后可直接输入；组合键不切换聊天。
- Windows 窗口使用右侧聊天栏；全屏鼠标移到视频右边缘即可呼出聊天，移开后自动收起，正在输入时保持展开；也可点击聊天按钮打开，点外部、关闭按钮或按 Esc 收起。Enter 发送；新消息在画面右侧显示 5 秒。聊天开关不改变全屏画面尺寸或播放状态。
- “我的昵称”会记住上次保存的内容，不公开 B 站账号信息。
- 房间最多 **5 人，包含房主**；满员时会提示加入失败。所有成员请使用同一版本。
- 所有人跟随房主时间轴。访客加入、加载、缓冲或断线不影响其他人，恢复后追上房主当前进度；房主缓冲时暂停全房。房主离线 2 分钟后云端结束房间，单个房间最长保留 24 小时。
- 播放权限取决于各自登录的 B 站账号；会员内容需要相应权限。

## 开发者入口

需要构建或维护项目时，可从以下文档开始：

- [架构与模块边界](ARCHITECTURE.md)
- [Agent 修改指南](AGENTS.md)
- [维护文档](docs/maintenance.md)
- [测试说明](docs/testing/README.md)
- [验证与回滚](docs/operations/verification-and-rollback.md)
- [云端房间部署](cloud/DEPLOYMENT.md)
- [片单交互设计](docs/design-docs/playlist-ui.md)
- [构建脚本](build-windows.cmd)

Windows x64 开发电脑可运行 `build-windows.cmd` 构建单文件程序；构建需要 .NET 10 SDK。源码也可通过 `dotnet run --project DownKyi/DownKyi.csproj` 运行。

Windows 和 Android 安装包统一输出到 `artifacts/releases/<版本>/<平台>/`，各自附带 `SHA256SUMS.txt`。构建中间文件位于 `artifacts/publish/`。版本只修改根目录 `version.txt`；普通脚本和文档使用小写短横线命名，.NET 项目、类型及标准入口文件保留各自平台约定。

## 项目与许可

DownKyi 默认数据目录为 `%APPDATA%\DownKyi`，可设置 `DOWNKYI_DATA_DIR` 指定其他目录。BiliCinema 基于 DownKyi Core 开发；许可和第三方组件归属见 [LICENSE](LICENSE) 与 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
