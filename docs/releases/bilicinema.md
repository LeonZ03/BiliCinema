## 下载与更新

- Windows x64：`BiliCinema-{{VERSION}}-win-x64.exe`，播放需要 Microsoft Edge WebView2 Runtime。
- Android 8+：`BiliCinema-{{VERSION}}-android-universal.apk`，沿用原签名，可覆盖安装并保留设置。
- 两个安装包均附于本 Release，使用 `SHA256SUMS.txt` 校验。

Windows 可在应用内检查 GitHub Release 更新；Android 1.6.13 起通过 BiliCinema 的 Cloudflare 域名检查并下载更新。Windows 1.5.0 及更早版本请手动下载，Android 旧版可覆盖安装。

## 本版更新

- Windows 新增[后台补集](https://github.com/LeonZ03/BiliCinema/blob/main/docs/download-repair.md)。在普通视频详情页选择原保存目录，程序会核对全部分 P 的音视频轨、时长和抽样解码结果，补齐缺集。也可通过命令行无窗口执行或只检查文件。
- 修复重启后 aria2 任务号失效引起的通信错误，改进暂停确认和断点续传。临时网络超时和服务器提前断开连接会有限重试。
- 请求字幕失败时，音视频仍可继续合并。仅下载字幕时会保留失败提示。
- Android 同步版本号，功能不变。

Android 不提供影片下载。房间最多 5 人，房主控制播放时间轴；账号播放权限与本机弹幕、画质等偏好各自独立。

[使用说明](https://github.com/LeonZ03/BiliCinema#readme) · [Android 说明](https://github.com/LeonZ03/BiliCinema/blob/main/android/README.md)
