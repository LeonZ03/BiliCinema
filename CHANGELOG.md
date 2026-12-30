# 更新日志

## [BiliCinema 1.6.20] - 2026-12-30

- Windows 新增[后台补集](docs/download-repair.md)，可在视频详情页或命令行检查全部分 P，复用已有下载进度，补齐缺失或损坏的音视频。
- 修复重启后失效的 aria2 任务号被误判为通信故障的问题。内置 aria2 不支持 WebSocket 时使用 RPC 确认暂停。
- 媒体地址探测超时、播放信息请求超时和服务器提前断开连接会有限重试。远端字幕失败不再阻断音视频合并。

## [BiliCinema 1.6.20] - 2026-12-30

- Windows 新增[后台补集](docs/download-repair.md)，可在视频详情页或命令行检查全部分 P，复用已有下载进度，补齐缺失或损坏的音视频。
- 修复重启后失效的 aria2 任务号被误判为通信故障的问题。内置 aria2 不支持 WebSocket 时使用 RPC 确认暂停。
- 媒体地址探测超时、播放信息请求超时和服务器提前断开连接会有限重试。远端字幕失败不再阻断音视频合并。

## [BiliCinema 1.6.19] - 2026-12-30

- 修复 Windows 下载页刷新画质列表时可能出现的空引用异常，避免中断多分 P 视频解析。切换画质或编码后，预计大小会同步更新。

## [BiliCinema 1.6.15] - 2026-11-19

- Android 修复发送消息及新消息滚动后输入框失去焦点，发送后可直接继续打字，空消息不再弹出错误气泡。
- Android 输入键盘只占用聊天区域，保持视频位置与尺寸；全屏聊天增加透明度，点击外部仅收起聊天，下一次点击再显示播放控制。
- Android 房间连接由带通知栏入口的前台服务持有，切换应用或界面重建时复用现有连接；退出房间结束后台服务。
- 房主与访客的弹幕开关均独立；Android 在本机保存弹幕偏好，房间协议继续只同步影片与播放时间轴。
- Windows 单按 Alt 可呼出或收起聊天并保留草稿，打开即聚焦输入；按住或使用组合键不反复切换。

## [BiliCinema 1.6.14] - 2026-10-25

- 汇集 1.6.2–1.6.14 的双端修复与界面调整：统一浅色首页和深色观影页，精简入口、弹窗和状态文案；自己的昵称与聊天消息靠右。
- 自动提取网页与 App 分享文字中的视频地址，支持含标题的 b23.tv 剧集链接；修复跨端入房后仍播放旧影片、访客意外暂停和未加载画面的问题。
- Android 登录后显示头像、昵称和 UID；增加画质、选集、弹幕与字幕操作，并通过内嵌官方播放器处理需要官方授权的受保护影片。
- Android 全屏按影片比例选择横竖屏，支持同方向翻转 180 度；聊天和键盘不再改变视频布局。非全屏控制栏仅显示画质与倍速。
- Windows 下载与观影共用登录状态；修复代理干扰本机下载引擎通信、快速切页卡住及反复准备下载工具的问题。返回首页只按身份暂停房间或本机，避免后台继续发声。
- Android 应用内更新改为 Cloudflare 同域下载，验证大小、摘要、包名、版本及原签名；Windows 继续通过 GitHub Release 更新。
- 清理本地旧版安装包与校验文件，更新发布说明，保留有效设计资源、签名身份和回退版本。

## [BiliCinema 1.6.1] - 2026-10-17

- Android 登录页默认显示原生扫码界面；登录验证成功后只保留简单状态，不再展示 B 站首页。
- 支持复制二维码图片，切换到聊天应用后仍可粘贴；扫码状态、确认、过期和网络失败均明确提示。
- 登录信息保存后重新读取并验证，退出页面不会放弃已开始的保存批次；刷新时取消旧请求，过期网页回调不能覆盖新状态。
- Android 创建、加入、恢复房间显示真实步骤和用时，失败保留中断位置，可重试或取消；收到有效房间状态后才显示完成。

## [BiliCinema 1.6.0] - 2026-10-17

- Android 重写为原生首页、播放器和聊天界面，手机横屏全屏、平板分栏；影片画面不再显示完整网页。
- 使用 Media3 在本机播放授权的 H.264/AAC DASH 或单段 MP4；登录使用独立的官方页面。网络、登录、格式和系统播放限制提供可重试提示。
- 修复 Android 换片、页面重建和退出时网络资源释放可能导致的闪退；慢连接期间保留取消与状态提示。
- 全屏点击视频右侧空白区域呼出聊天，点击抽屉外关闭并保留草稿；新消息在右侧显示昵称和内容。
- 云端及 Windows 改为跟随房主：访客加载、缓冲、切后台或断线不暂停其他成员，恢复后追赶房主；房主缓冲仍暂停全房。
- 修复 Windows 播放器初始化、恢复与延迟事件回声对房间播放意图的干扰。
- 保留既有应用内更新与 Android 发布签名，安装包和 Release 附件继续包含版本号。

## [BiliCinema 1.5.1] - 2026-10-15

- Windows 安装包与 Release 附件统一使用带版本号和平台的文件名；更新器同步支持新命名和校验清单。
- Windows 构建入口统一为 `build-windows.cmd` / `script/build-windows.ps1`，双端安装包按版本和平台归档到 `artifacts/releases/`。
- 移除已被当前发布流程替代的上游旧标签脚本，清理旧构建包。
- Windows 1.5.0 及更早版本需手动升级至本版，之后可通过应用内更新安装带版本号的包。

## [BiliCinema 1.5.0] - 2026-10-15

- 房间控制服务迁至 Cloudflare，电脑、安卓手机和平板连接同一云端房间；房主无需运行本地服务器或隧道。
- 新增 Android 客户端，支持扫码登录、选片、同步播放和聊天；各设备直接从 B 站播放视频。
- 登录网络、代理、TLS 和协议异常显示为可恢复的错误信息，避免扫码操作因网络故障退出程序。
- Windows 与 Android 新增版本提示、下载校验和更新安装流程，发版同时提供 EXE、签名 APK 和 SHA-256 校验文件。
- 云端使用可休眠 WebSocket 和独立房间状态，限制五人，处理房主重连、过期回收及失效邀请。

## [BiliCinema 1.4.0] - 2026-10-09

- 邀请地址改为固定域名，云端按房间路由到各自房主电脑，支持多个房间同时使用；每间仍最多 5 人。
- 使用独立的托管 Tunnel 会话替代旧 Quick Tunnel，等待连接注册后再验证公网 WebSocket；限制早期失败连接的复用，改善创建房间等待不稳定的问题。
- 房主心跳维持路由，短暂断线可恢复；结束房间立即撤销邀请，异常离线超过两分钟后回收房间路由与 Tunnel 资源，删除失败自动重试。
- Tunnel 子进程绑定 Windows 主程序生命周期，强制关闭 exe 时也会退出；清理时撤销旧凭据并断开残留连接。
- Cloudflare 管理凭据只保存在云端，exe 不携带账户 API Token；清理旧隧道实现并补充部署文档。

## [BiliCinema 1.3.6] - 2026-10-07

- 先创建本机房间，再准备公网邀请；Cloudflare 较慢或失败时可单独重试邀请，不会重复创建本机房间。
- 公网就绪检查改为直接验证访客使用的 WebSocket，采用逐步延长的重试间隔；Windows 隧道固定使用 HTTP/2，避免等待不可用的 QUIC 后再降级。

## [BiliCinema 1.3.5] - 2026-10-07

- 聊天呼出区域避开播放器底部控制栏与右下角按钮，窗口与全屏模式一致。
- 访客点击“结束房间”提示仅房主可结束，可选择离开；不会自动退出当前房间。
- 聊天输入提示分为两行，Alt 收起单独显示。

## [BiliCinema 1.3.4] - 2026-10-07

- 创建房间显示步骤完成度、当前操作、检测次数和已用时间，失败后保留停留步骤；左下角显示实际程序版本。
- 地址请求与公网连接分开等待，HTTP 和 WebSocket 分别检查，放宽较慢网络的单次连接预算。
- 结束房间释放本机服务与隧道，重建使用新地址；握手完成后才标记入房，旧连接与同步任务随生命周期取消。

## [BiliCinema 1.3.3] - 2026-10-07

- 窗口与全屏模式均可从视频右边缘呼出聊天，未输入时移出延迟收起；输入和选字期间保持展开，Alt 收起并保留草稿。
- 聊天收起不再使用 Esc 或点击视频，避免退出全屏和暂停播放；播放器自检暂停干扰聊天的鼠标探测。
- README 开头明确支持多人在各自电脑登录同一 B 站账号，下载页来源说明加入 DownKyi 原有标志。

## [BiliCinema 1.3.2] - 2026-10-07

- 修复播放器误入小窗模式时出现拖动光标、底部控制栏和进度条缺失；切集后继续检查并恢复播放器状态。
- 同步图标在单人观看时也显示，点击检查播放器；房间内同时同步播放进度。
- 修复访客看不到房主暂停、跳转、播放等操作提示；连续操作逐行显示，各自约 1 秒后消失。
- 托盘和应用名称统一为 BiliCinema，修正 A 方案 Logo 的外围白边。

## [BiliCinema 1.3.1] - 2026-10-06

- 改用用户确认的 A 方案 Logo，直接从原始定稿提取程序、页面和二维码分享卡片图标，保留形状、比例与颜色。
- 下载影片页补充 DownKyi Core 开源项目来源说明。
- 清理旧设计预览、一次性发布恢复脚本和过时维护指引；现行架构、交互约定及发布验证规则集中到正式文档。
- 保持最多 5 人观影及现有播放、聊天、登录和下载功能。

## [BiliCinema 1.3.0] - 2026-10-06

- 启用方案 B 观影室 Logo，统一程序、页面与二维码分享卡片标识。
- 房间最多支持 5 人（1 位房主、4 位访客），选片、选集、控制提示和聊天广播给所有成员。
- 分别维护每位访客的就绪、缓冲和重连状态；满员后拒绝第六人加入，离开或断线可释放在线席位。
- 房间公开成员标识与私有重连凭据分离，聊天和状态广播不包含重连凭据。
- README 与房间协议文档更新为多人模式，所有房间成员需一起升级。

## [BiliCinema 1.2.2] - 2026-10-06

- 全屏变化通过播放器事件立即通知桌面窗口，减少进入和退出全屏时的响应等待。
- 将布局监听限制在播放器外壳及其周边，避免弹幕动画触发重复整页扫描。
- 仅在全屏状态变化或页面重新加载时更新视口样式。

## [1.2.1] - 2026-10-03

### Reliability And Release

- 本版本包含未发布 `v1.2.0` 的全部功能、修复与跨平台套件内容。
- release-safety fixture 现在会隔离外层 workflow 的 `GITHUB_REF`，并在预发布测试中明确模拟匹配的正式 tag 情境，避免只在 tag-triggered workflow 才出现版本误判。
- `v1.2.0` tag 保持不可变且未建立 GitHub Release；`v1.2.1` 从最新 `main` 作为替代发行版。

## [1.2.0] - 2026-10-02

### Features

- 内建下载器改为 DownKyi 自有的 HTTP Range 引擎，以有界并发直接写入分段位置、持久保存每段进度，并兼容既有 `.download` 续传资料。
- 单视频下载设置可选择具体字幕轨；音视频内容不完整时会在建立任务前统一提示使用可用内容或跳过，并支持同类冲突套用到全部项目。
- 弹幕下载新增 Bilibili XML 与 ASS + XML 输出，并支持本机表情／特殊字符清理、关键字屏蔽及发送者 UID 屏蔽。
- 支持 Bilibili `list/<MID>?sid=<SERIES_ID>` 系列列表地址、浏览器 Cookie 导入，以及已完成下载历史的按需载入与分页。

### User Interface

- 桌面界面统一为 Fluent 风格的 Light／Dark semantic surfaces，并更新情境式左侧导航、选中／焦点状态、设置页、工具箱、下载列表与视频详情布局。
- 视频详情重新解析时会保留既有内容与操作脉络；搜索框、下拉选择、批次下载和下载状态提示的键盘焦点及交互反馈更清晰。

### Bug Fixes

- 下载产物改用任务私有 staging 与原子发布，避免背景清理删除非本任务档案或覆盖外部出现的同名目的地；跨安装目录也会在产品启动前执行同一单实例保护。
- 旧版下载资料迁移、active task／completed history 权责、输出保留键与损坏列分页均改为明确的持久化边界，保留既有任务、进度、已发布档案与隔离资料。
- 内建下载续传会验证强 ETag、保守的 Last-Modified 时间窗及必要的重叠内容；aria2 完成结果、DURL timeline、最终音视频 stream 与实际 decode 也会在提交完成前验证。
- “全部暂停／恢复”现在由下载 scheduler 统一关闸、确认 active aria2 GID 的暂停事件，并优先恢复本次暂停的任务；等待中的任务保持等待，WebSocket 通知不可用时回退既有 RPC 状态确认。
- 修复所选画质缺少偏好 codec 时无法回退到可用串流、番剧试看被误当正式播放流、DASH backup URL 为空、重复 buvid Cookie，以及完成历史与批次操作的竞态问题。
- 修复 Windows UI apartment、登录档外部更新、好友返回状态、下载批次跨导航、视频解析可见性与多个 Fluent 控制项的焦点／尺寸问题。

### Security And Diagnostics

- 封面请求保持匿名并统一为 HTTPS；下载失败与反馈 Issue 预填会移除外部资源 URL，同时保留可复制的脱敏诊断。
- 更新检查统一使用 SemVer 2.0.0 precedence；手动检查更新不会显示或执行“跳过此版本”，自动启动提示才可保存该选择。

### Reliability And Release

- release subject、package validator 与 previous-tag resolution 改为从 `version.txt` 和 annotated first-parent SemVer 历史衍生，不再复制版本专属脚本或测试名称。
- CentralTestRunner、跨平台 process supervision、Windows ETW、macOS bundle／DMG 与 Linux AppImage 启动验证改用明确 readiness／lifecycle state，并保留首次失败与 cleanup 诊断，不以固定等待时间判断完成。
- 更新固定 FFmpeg mirror，并维持 package manifest、SHA-256、aria2／FFmpeg 内容、版本与跨平台启动闸门。

## [1.1.6] - 2026-09-11

### Bug Fixes

- 修复 macOS `codesign` 修改内置 aria2c 后，运行时 checksum sidecar 仍保留签名前摘要，导致下载服务完整性检查失败并拒绝启动的问题。
- macOS x64 与 arm64 现在都会在 nested signing 后刷新最终 aria2c 摘要，并对最终 App、挂载的 DMG 及 `ditto` 复制后的 App 重新验证签章、架构、checksum 与 RPC readiness。

### Security

- 保留原始 aria2 artifact 的 supply-chain SHA-256 验证，并将其与签名后最终交付字节的 runtime integrity domain 明确分离；缺失、格式错误、symlink 被替换或内容遭篡改时继续 fail closed。
- Custom Aria 继续要求 `downkyi-secure-redirect-v2`；标准 aria2 与 Motrix 不再被含糊地表示为兼容端点，并会返回明确的安全能力诊断。

### Release

- 没有 Apple Developer ID 凭证时，macOS 套件继续使用经过完整原生 package、DMG、复制及 aria2 bootstrap 验证的 ad-hoc signing；本版本不宣称经过 Apple notarization 或具备 Gatekeeper trusted distribution。

## [1.1.5] - 2026-09-11

### Bug Fixes

- 下载运行时启动失败现在会进入明确的 Faulted 状态，拒绝后续排队，并将已经由运行时拥有、但尚未执行的任务转为 Failed，避免任务永久停留在 Queued。
- 启动恢复在既有任务 gate 内重新读取持久状态，保留用户在快照之后执行的暂停或终止操作；启动故障会显示脱敏且可复制的诊断信息。

### Release

- 本版本包含未发布 v1.1.4 的全部修复，包括 macOS ad-hoc 签名不再启用 Hardened Runtime，以及对应的 DMG、严格签章与复制后启动验证。
- `v1.1.4` tag 保持不可变；`v1.1.5` 从最新 `main` 重新执行完整发布闸门并作为替代发行版。

## [1.1.4] - 2026-09-10

### Bug Fixes

- 修复无 Apple Developer ID 凭证时，macOS ad-hoc 签名仍启用 Hardened Runtime，导致 macOS 26 因 Library Validation 拒绝加载 `.NET` 的 `libhostfxr.dylib`、应用在显示 UI 前以状态 130 退出的问题。
- 支持没有音频轨的 DASH 视频下载，并补齐音频选择边界。
- 下载恢复会等待既有 worker 完全停止后再重新排队，并持久保存 NFO 下载选择。

### Architecture And Reliability

- 下载请求内容与执行输入改为不可变的 typed snapshot，避免执行期间读取变化中的 UI 或任务状态。
- 加强 PowerShell runner exit-code、CI timeout 分类与 settings roundtrip 回归。

### Release

- 无 Apple credentials 的 macOS 套件继续使用 ad-hoc signing，并在 macOS 26 arm64 验证签章不含 Hardened Runtime、严格 bundle 完整性、DMG 挂载及 `ditto` 复制后启动。
- Developer ID 模式继续保留 Hardened Runtime、entitlements、notarization、stapling 与 Gatekeeper 验证；ad-hoc CI 成功不表示 Apple trusted distribution。

## [1.1.3] - 2026-08-29

### Security

- 动态字幕 JSON 下载不再向 Bilibili 回应指定的 host 发送登录 Cookie 或 buvid，避免凭证泄漏到跨来源地址。

### Bug Fixes

- 修复 QR 登录只保存部分回调参数的问题：现在会收集完整 `Set-Cookie` session、原子写入登录档、重新载入并通过 `/nav` 验证，避免关闭并重启应用后丢失登录状态。
- 修复 Windows 将 `//host/path` 字幕地址误判为 UNC / `file://` 而导致特定影片字幕无法下载的问题；protocol-relative 地址会补为 HTTPS，并拒绝 `file:`、`ftp:`、`data:` 等非 HTTP scheme。
- 字幕 URL 的 URI parser 只负责验证，不再 canonicalize CDN path 或 query；`%7E`、`%2F` 等 percent-encoded spelling 会保持 Bilibili 回应的原始形式。

### Reliability

- 下载 shutdown 遇到 owned worker timeout 时会 fail closed，不再记录错误后回报成功；test runner routing 与 SQLite pool ownership 同步加强。
- 更新六平台发布所使用的固定 FFmpeg mirror，并保留 archive layout、执行、SHA-256 与 encoder 验证。

### Release

- Windows、Linux 与 macOS 套件继续使用单一 `version.txt`、严格 Release build、完整测试、package manifest 与 SHA-256 sidecar gate。
- macOS 发布只允许完整 Developer ID / notarization / stapling / Gatekeeper 验证，或无凭证时的 ad-hoc signing + strict bundle / DMG / launch 验证；不接受部分凭证或未验证产物。

## [1.1.2] - 2026-08-20

### Bug Fixes

- 修复影片详情页载入完成后「解析影片」与「下载选中」仍可能保持停用的问题，并防止异步 Command 状态更新时重复执行。
- 修复 macOS 最终 App bundle 的资源封印可能在打包过程中失效的问题；所有内容复制与权限修改完成后才签章，并在建立 DMG 前强制执行 `codesign --verify --deep --strict`。

### Release

- macOS x64 与 arm64 在未配置 Apple Developer 凭证时使用 ad-hoc 签章；bundle 完整性验证失败会阻止 hash 与上传。
- v1.1.2 的 macOS DMG 不是 Developer ID 签章、Apple notarized、stapled 或 Gatekeeper-trusted 发行版；完整 Apple 凭证可用时，既有 workflow 仍支持这些额外步骤。

## [1.1.1] - 2026-07-29

### Security

- 恢复 aria2 HTTPS 凭证与主机名称验证，移除旧 `UseSsl` 下载降级能力；
  旧设置字段仅用于一次性相容读取并在下一次保存时移除。
- 内建 aria2 使用随机 loopback port、高强度 RPC secret 与受限临时设置
  档，Cookie 和 secret 不再进入程序命令列。
- Cookie 改为符合 HTTPS Bilibili host 范围的任务级 header，携带凭证
  时禁止重新导向；远端自订 aria2 RPC 强制 HTTPS 且不跟随重新导向。
- 新增六 RID 真实 aria2 TLS 合约闸门，以及来源 tag、commit、SHA-256
  与尚缺可重现建置/SBOM/provenance 的明确审计记录。

### Reliability

- 修复 Windows 测试宿主偶发残留前台执行绪的问题：测试资料清理由同步 `ProcessExit` handler 改为可等待的 assembly fixture，Avalonia 测试改用 assembly-scoped headless session，正式 Host、Dispatcher、SQLite 与应用关闭路径均有确定性 teardown。
- 修复 protocol-relative 图片来源被误当成 Windows UNC 路径而阻塞 `File.Exists` 的问题。

### Release

- `v1.1.0` 标签保持不可变；其发布草稿在 Windows lifecycle 问题确认后撤回，不作为正式发行版。`v1.1.1` 是包含根因修正及长期质量门槛的替代版本。
- 新增 tag 与 `version.txt` 的自动一致性检查，防止错误标签发布成另一版本的套件。

## [1.1.0] - 2026-07-29

### Architecture

- 移除 Prism、DryIoc、EventAggregator、RegionManager、ContainerLocator 与字串 ViewName navigation，改用 Microsoft Generic Host、Microsoft DI、CommunityToolkit MVVM 与 typed navigation history。
- 建立可执行的 Domain、Application、Infrastructure、Desktop 边界；`DownKyi` 只保留最小启动入口，Core 不再拥有 Avalonia/XAML/logging 实作。
- 让 Domain `DownloadTask` 成为 durable 状态权威，新增、续传及启动恢复直接以 `DownloadTaskId` 进入 bounded channel，不再轮询 UI collection。

### Download And Media

- 下载流程拆成播放地址解析、媒体下载、附属档案、混流、验证与完成阶段，并统一 retry policy、取消和错误分类。
- 修复删除任务残留大型临时档、重启从零下载、多段 DURL 暂存 key 冲突、错误排序及不可 seek MP4 被误判成功。
- 多段 DURL 使用 FFmpeg 重建时间戳与索引，并由 ffprobe 验证中段/尾段 seek；GPU encoder 失败时自动回退 CPU。
- aria2 与内建下载器支持可配置分片与高速模式，诊断同时显示 MB/s 与 Mbps，避免把单位显示误当成带宽限制。

### Bilibili And User Workflows

- 建立 WBI key provider、single-flight 刷新与一次性失效重试，修复启动后立即解析、旧 key 及并发解析失败。
- 修复普通影片、番剧、课程播放流 envelope、AI 字幕空档、SRT 毫秒时间码与可选 JSON payload 被默认空物件遮蔽。
- 支持 `bilibili.com/list/数字`、收藏夹/投稿内搜索、复选与清空选择，并在 typed back navigation 中保留页码、查询和列表状态。
- 修复多层返回建立重复页面、返回箭头无效、关闭后无法退出/重开及启动操作覆盖输入等生命周期问题。

### Diagnostics, Quality And Compatibility

- 日志改为脱敏、bounded async rolling sink、retention 与 diagnostic bundle，不记录完整本机路径、Cookie、敏感 URL 或账号识别资料。
- 默认启用 .NET `AnalysisMode=All`、warnings as errors、严格跨平台 PR CI、CodeQL、依赖稽核、秘密扫描、Host/XAML smoke 与 deterministic API/下载回归测试。
- 保留既有 settings JSON、legacy SQLCipher SQLite、未完成任务、GID、partial file map、completed segment keys 与 resume state 相容性。
- Windows x64/x86、Linux x64/arm64 与 macOS x64/arm64 发布流程验证 .NET、aria2、FFmpeg、ffprobe、Fluent theme、版本和 SHA-256 manifest。

## [1.0.31] - 2026-07-08

### Bug Fixes

- 修复 Windows release pipeline 的 trimming annotations：下载记录 JSON 改用 source-generated `JsonSerializerContext`，NFO 输出改为显式 `XmlWriter`，避免反射序列化在裁剪场景下产生风险。
- 修复 macOS release pipeline 的 Homebrew annotations：移除 `HOMEBREW_NO_INSTALLED_DEPENDENTS_CHECK`，并在 runner 上卸载未信任的 `aws/tap` 后再安装打包工具。

### CI

- 暂停发布不安全的 Windows `-trimmed` 包；当前 Avalonia / Prism / Xaml.Behaviors / Newtonsoft.Json 组合不适合 full trim，继续发布会造成大量 ILLink 警告并存在功能被裁剪的风险。
- Windows release 现在只发布正常 self-contained zip，保留可用性与 CI 输出干净度。

## [1.0.30] - 2026-07-08

### Bug Fixes

- 修复下载中删除任务后，硬盘上已产生的临时文件、`.aria2` / `.download` 控制文件与相关输出文件不会同步删除的问题。
- 修复重启应用后下载任务可能因为临时文件名、Aria gid 或进度状态未及时落盘而从 0 重新下载的问题。
- 修复登录 Cookie 缓存 List 被请求流程追加 `buvid3` / `buvid4` 后持续膨胀，可能导致 431/400 请求错误的问题。

### Features

- 关于页面新增诊断日志入口，可快速打开日志目录并导出脱敏诊断日志。
- 诊断日志导出会过滤近期错误、崩溃与超时信息，并自动遮蔽 Cookie、token、邮箱、用户路径与 uid 等敏感内容。

### Refactor

- 下载任务删除流程统一为「停止下载器、移除列表/数据库、清理磁盘产物」，降低残留大文件与孤儿 aria 任务风险。
- 下载服务在分配临时文件名、取得 Aria gid、完成分段与失败状态时即时持久化，提升异常退出后的续传可靠性。
- 内建下载器启用自动续传 metadata，Aria 单任务明确设置 `continue=true`、固定输出名并禁用自动改名。
- Cookie header 生成集中去重，`GetLoginInfoCookies()` 改为返回快取副本，避免呼叫端污染登入快取。
- 日志系统增加脱敏写入与诊断导出路径，减少终端机/日志中暴露用户本机路径与个人资料的机会。

## [1.0.29] - 2026-07-08

### Bug Fixes

- 修复关闭主窗口后 aria2c 子进程可能继续驻留并锁住日志/资料目录的问题。
- 退出流程增加 bounded shutdown 与 tracked aria2 fallback kill，避免主进程先退出、下载子进程残留。

### Performance

- 下载中、已完成下载、历史、收藏、公开收藏与视频详情列表改用批次集合更新/虚拟化，降低大量资料时的 UI 卡顿。
- 下载记录加入流程改为批次更新 UI，移除逐笔 `Thread.Sleep` 节流。
- 主窗口消息提示与登录轮询改为可取消的异步延迟，不再占用背景线程。

### Refactor

- 使用者资料预设迁移到 AppData，并保留 `DOWNKYI_PORTABLE`/portable marker 与 `DOWNKYI_DATA_DIR` 覆写模式。
- 新增 Cache/Logs/Aria/Storage retention maintenance，长期使用时自动清理过期日志、缓存和临时文件。
- 收藏、历史、影片详情、下载前置解析、字幕/弹幕/封面下载等网络路径补齐 `CancellationToken`。
- protobuf 弹幕模型改为从 `dm.proto` 透过 `Grpc.Tools` 于 build 时产生，移除手工维护的巨大 `Dm.cs`，并新增 CI 检查。

## [1.0.28] - 2026-07-08

### Bug Fixes

- 修复点击主窗口右上角关闭后进程仍驻留后台的问题。
- 修复主窗口关闭后单例锁未释放，导致再次双击应用无法打开主界面的问题。

### Refactor

- 将主窗口关闭路径显式接入应用退出流程，并为下载服务、启动任务和日志 flush 增加退出等待上限。
- 退出时释放单例 mutex，避免异常关闭路径阻塞后续启动。

## [1.0.27] - 2026-07-07

### Refactor

- 清理 Release build nullable、未使用成员与潜在 null reference 警告，使 Release build 回到 0 warnings。
- 移除非 UI 必要的 `async void` 用法，改用 `Task`、异步命令与集中记录未观察例外。
- 收紧下载、视频解析、空间页、收藏、历史与设置相关模型的 nullability 合约，减少隐藏 NRE 风险。

### Performance

- 减少启动与下载管理流程中的同步等待和不可观察异步执行，降低 UI 卡顿与死锁风险。
- 改善下载服务与 ViewModel 的异步入口，避免背景任务例外在终端机中无上下文爆出。

## [1.0.24] - 2026-04-01

### Bug Fixes

- 优化登录信息读取
- 优化settingsManager
- 移除freesql
- 修复剪贴板读取问题 (#437)
- 修复设计器无法预览 (#436)
- 修复重复下载检测逻辑错误 (#424)
- 修复字幕毫秒计算 (#413)
- 修复合集解析错误 #396

### Features

- 添加agent.md
- 新增自动定位并选中视频的功能 (#431)

### Miscellaneous Tasks

- Avalonia更新至11.3.13
- 修改README.md
- 升级依赖版本
- Avalonia更新至11.3.10
- 修改配置项aria默认端口 (#427)
- Avalonia更新至11.3.9
- Avalonia更新至11.3.7

## [1.0.23] - 2025-09-23

### Bug Fixes

- 修复在linux存在的异步Result死锁问题
- 修复downloaded_files更新问题，避免重复下载 (#387)
- 修复直接枚举会被修改的集合引发的异常 (#381)
- 修复cookie urlencode导致的课程无法下载 #361
- 增加design判断修复design会修改窗口位置
- 修复深拷贝代码导致的意外无法解析hires和杜比音质 #355
- 修改默认解析方式为api
- 优化打开文件和url的操作，使用avalonia提供的方法
- 优化数据迁移流程，增加连接尝试和错误处理 (#359)

### Miscellaneous Tasks

- Avalonia更新至11.3.6 (#389)
- 调整api请求超时时间以及重试次数 (#385)

### Refactor

- 实现ImmutableObservableCollection解决枚举时集合修改问题 (#384)
- 修改异步命令创建参数 (#388)
- 使用avalonia的keybindings

## [1.0.22] - 2025-08-19

### Bug Fixes

- 还原番剧解析代码 #354

### Miscellaneous Tasks

- 优化ci构建，使trimmed正确移除程序集

### Refactor

- 消除对WebClient程序集的依赖 (#350)

## [1.0.21] - 2025-08-10

### Bug Fixes

- 优化剪切板相关代码
- 修复番剧无法解析高清晰度问题
- 使用新版bv av互转算法
- 禁止SYSLIB5005警告
- 修复去水印页改变文本状态影响外部滚动容器 (#334)
- 修复部分接口未登录风控问题
- 修复下载过程中退出导致的数据错乱 #321
- 删除已下载视频时同步删除粗base表数据
- 优化cookie处理
- 修复返回引用类型导致的设置保存失败
- 规范路径拼接
- 修复下载中关闭软件导致的数据异常 Fixes: #321
- 优化设计器启动 (#320)
- 修复数据迁移失败 (#313)
- 将音频编码字段改为可空类型 (#311)
- 修复flv视频无法解析下载 (#306)
- 修复选择驱动器根目录闪退 #305
- 修复内建下载器暂停恢复的功能
- 修复修改aria2端口后无法正常通信问题
- 优化视频下载，避免二次解析 (#304)
- 修复切换选中合集会丢失选中高亮色 (#302)
- 调试无法启用DevTools
- 修复无法通过监听剪贴板进入用户空间
- 修复无后缀字幕文件重名可能导致复制失败的问题
- 修复代理设置项排列错误

### Documentation

- 加入issue模板 (#347)

### Features

- 增强崩溃日志记录 (#348)
- 加入生成视频元数据功能 (#322)
- 去水印工具加入水印定位 (#319)
- 加入启动自动更新检测 (#317)
- 支持保留窗口大小和位置 #312 #261
- 新增导航对鼠标回退键的支持

### Miscellaneous Tasks

- Ci发布增加windows trimmed并优化macos签名
- 将裁剪发布分离到独立发布配置文件

### Refactor

- 修改弹幕下载不再生成临时文件 (#329)
- 使用信号量控制下载器同时下载数 (#328)
- 减少配置文件io次数并去除加密 (#324)
- 重构数据库并优化下载列表相关逻辑
- 请求由WebRequest替换为HttpClient (#314)
- 去除inter字体包 (#308)

### Styling

- 代码清理

## [1.0.20] - 2025-05-08

### Bug Fixes

- 修复部分番剧解析异常

### Miscellaneous Tasks

- Macos打包添加公证
- 升级avalonia到最新版

## [1.0.19] - 2025-04-30

### Bug Fixes

- 修复日志无限膨胀 #273

### Refactor

- 代理设置重构，默认无代理,可选无代理、系统代理、自定义代理

## [1.0.18] - 2025-04-25

### Bug Fixes

- 修复编译问题和升级avalonia版本
- 优化datagrid宽度
- 优化asyncImageLoader内存占用
- 修复vs打开项目兼容性
- 修复字幕下载 Fixes: #254
- 修复收藏夹页面返回概率会出现的崩溃
- 修复我的订阅页面显示效果
- 修复个人空间-我的订阅 点击出现的崩溃
- 修复解析闪退 Fixes: #244
- 下载闪退 #244

### Features

- 视频解析页DataGrid新增排序功能
- 调整主窗口默认位置至屏幕中心
- 加入页面跳转
- 完善观看历史无限滚动功能
- 个人空间-历史记录 加入增量加载，支持无限滚动

### Miscellaneous Tasks

- 升级avalonia到最新版并替换Xaml.Behaviors包
- 升级avalonia到最新版并替换Xaml.Behaviors包

### Refactor

- 更改解析页DataGrid选中行高亮颜色
- 触发加载数据修改为异步命令
- 重新实现无限滚动功能

## [1.0.17] - 2025-03-19

### Bug Fixes

- 优化部分代码并修复hires音频问题 Fixes: #235
- 修复精简aria2后导致的参数问题
- 修复错别字 Fixes: #180

### Features

- 在视频解析页面中，新增支持视频av或bv号搜索
- 导航离开或页面刷新重置分割器的影响

### Miscellaneous Tasks

- 升级action版本

### Refactor

- 优化视频解析页页面布局，增强合集数较多时的体验
- 投稿视频页图片展示代码改进
- 改进视频投稿页面，先展示完信息后设置图片
- 移除macos aria2二进制文件，改为构建时下载专用版本并同步修改打包脚本

## [1.0.16] - 2024-11-29

### Bug Fixes

- 加入bvuid3和bvuid4可能解决无法解析的问题

## [1.0.15] - 2024-11-26

### Bug Fixes

- 修复macos闪退问题 #179

## [1.0.14] - 2024-11-25

### Bug Fixes

- 优化部分nullable代码
- 修复视频标题显示为合集标题
- 合集选中使用cid区分
- 修复合集选中

### Features

- 合集选中使用cid区分

### Refactor

- 改进GetVideoSections代码

## [1.0.13] - 2024-10-14

### Bug Fixes

- 修复个人空间加载完成前退出登录导致的崩溃
- 小修复登录二维码容易生成失败
- 修复在已下载中，只存在弹幕或字幕文件夹会打不开

### Features

- 加入版本检测

### Refactor

- 补全打开文件夹后缀

## [1.0.12] - 2024-10-05

### Bug Fixes

- 去掉字幕的自动生成后缀 Fixes: #144
- 修复windows无法打开相关网址的问题 Fixes: #147
- 修复选择下载路径时引发的另一个问题
- 修复选择下载位置时，列表未触发正确的更新
- 升级avalonia至11.1.3以使用DataGrid新的IsSelected binding

### Features

- 加入版本检测

### Refactor

- 版本检测修改
- 检查更新完善

## [1.0.11] - 2024-08-05

### Bug Fixes

- 修复视频发布时间错误问题Fixes: #103
- 使用webpage解析失败回退api方式
- 修复解析选中项失败的问题
- 加入使用webpage无法解析会回退到api解析解决webpage覆盖面的问题 Fixes: #115

### Features

- 升级Avalonia到11.1版本
- 替换内建下载器
- 加入已下载列表按下载时间倒序 Fixes: #114

## [1.0.10] - 2024-05-07

### Bug Fixes

- 修复多分类错误应用解析项问题 Fixes: #79
- 修复没有可以打开网址的程序导致的打开链接崩溃的问题 Fixes: #84
- 移除TextTrimming="CharacterEllipsis"导致的带有emoji的textblock崩溃 Fixes: #86
- 修复样式问题 Fixes: #80
- 修复下载时开启自动添加后缀文件夹不存在时闪退问题 Fixes: #78 #74

### Miscellaneous Tasks

- Update github workflows

## [1.0.9] - 2024-04-08

### Bug Fixes

- 优化暗黑模式表现并修复dialog暗黑模式异常问题
- 弹幕下载添加参数修复弹幕不完整 Fixes: #52

### Features

- 添加下载纯音频时使用mp3格式以修复各个播放器对aac的兼容问题 Fixes: #49 #56
- 基本支持暗黑模式(还有部分图标和dialog没有支持)
- 支持主题切换并修复部分问题
- 修复多次选择存在的重复下载问题

## [1.0.8] - 2024-03-05

### Bug Fixes

- 修复自动添加后缀重启无法正确显示设置状态 Fixes: #33

### Features

- 仅允许单实例同时运行
- 游客添加随机buvid3解决部分接口风控(真实buvid3暂未实现、后续可以考虑)
- 添加使用WebPage方式解析解决风控问题(仅限普通视频，番剧、课程未实现) #37 #36

## [1.0.7] - 2024-02-05

### Bug Fixes

- 使用avalonia旧版本修复windows7报错 Fixes: #31
- 修复剪切板中的收藏夹url无法获取到信息
- 修复收藏夹无法显示视频列表的问题
- 使用avalonia的nightly版本
- 文件命名av标签添加av的前缀使意义更加明确
- 修复特殊文件名导致闪退问题 Fixes: #18

### Features

- 添加一种收藏夹url的支持 Fixes: #30
- 添加文件已存在自动重命名的开关 Fixes: #27 Fixes: #21
- 加入linux arm64构建脚本

### Miscellaneous Tasks

- 去掉rpm arm64构建
- 去掉rpm arm64构建

## [1.0.6] - 2024-01-15

### Bug Fixes

- 修复windows上部分输入框样式不正确
- 修复异常出现的杜比音频
- 登录页面优化动画显示
- 首页未登录添加登录文字
- 修复输入错误参数导致ffmpeg异常而导致的软件闪退问题 Fixes #14
- 优化模态框示显示效果
- 去掉窗口边框以优化显示效果

### Features

- 修改ffmpeg为自编译版本。减少包大小

### Miscellaneous Tasks

- 将linux编译ci基础环境更换为20.04

### Revert

- "fix: 优化模态框示显示效果"

### Styling

- 修改部分代码样式

## [1.0.5] - 2024-01-01

### Bug Fixes

- 修复复制封面链接无效
- 暂时修复由于AvaloniaUI的bug导致的带有padding的scrollViewer 里面的textBlock裁剪不正确

### Features

- 优化工具箱滚动代码
- 优化边框ui
- 加入剪贴板监听支持(实验性)
- MacOS加入应用签名以修复应用程序已损坏 Fixes #12
- 加入自定义aria2支持

### Revert

- "feat: 优化边框ui"

## [1.0.4] - 2023-12-27

### Bug Fixes

- 修复全选无效的问题 Fixed: #11
- 修复debug模式报错
- 修复只下载音频无法混流 Fixes #10
- 修复工具箱错误

### Features

- 指定字体优化windows上的显示效果
- 添加ffmpeg日志记录

### Miscellaneous Tasks

- 更新readme
- 更新readme
- 更新readme
- Ffmpeg固定版本
- 修改readme
- 去掉每次提交运行ci

## [1.0.3] - 2023-12-24

### Bug Fixes

- 修复dialog字体问题
- 优化代码命名
- 修复关注列表首次加载空白 Fixes #8
- 修改图片生成质量

### Features

- 添加重复下载提醒的设置
- 添加弹幕屏蔽类型

## [1.0.2] - 2023-12-21

### Bug Fixes

- 修复基本设置和弹幕设置部分无法保存的问题 Fixes #5
- 优化dialog样式和修复dialog的相关bug
- 修复下载设置磁盘剩余空间和取消浏览的bug
- 修复历史记录显示bug
- 修复视频设置样式问题
- 修复无法保存编码、画质、音质 Fixes #3  [ci skip]

## [1.0.1] - 2023-12-20

### Bug Fixes

- 修复投稿页面样式问题
- 修复关注页面点击up不跳转
- 修复多分片不显示
- 命名修复
- 修复下载管理tips显示错误
- 修复下载全部无效的bug

### Features

- Linux支持打开文件和文件夹
- 修改macOS最低支持版本为10.15

### Miscellaneous Tasks

- 发布v1.0.1
- 添加更新日志

## [1.0.0] - 2023-12-19

### Bug Fixes

- Linux图标问题
- 修复发布在macOS和linux上的一些问题
- 修复下载列表不显示和提示框异步问题
- 修改发布配置
- 正确处理各个系统的文件路径并兼容8.0中断性变更
- Macos和linux正确获取相关目录。windows继续使用当前目录
- 正确获取临时文件路径
- 修复ui上的问题
- 修复下载列表删除无效
- 修复提示框异步问题
- 修复视频详情页滚动导致选项丢失
- 修复解析中滚动闪退
- 修复拼写错误

### Features

- 添加图标
- 修改icon
- 修改ci
- 修改ci
- 一些属性
- 修正命名
- 完善构建
- 添加windows获取aria2和ffmpeg脚本
- Macos打包脚本
- 添加统一的跨平台处理函数
- Windows加入图标
- Windows和macOS添加aria2支持
- 支持aria2
- 升级AvaloniaUI版本
- 修改referer和origin为移动端，目前测试是可以减少风控。未经详细测试
- 保存当前页面服务，减少new的开销和接口调用次数
- 更新wbi签名
- 支持文件名设置支持拖动
- Bump Avalonia version
- Update README.md
- 首次完成测试

### Miscellaneous Tasks

- Release v1.0.0
- 修复macOS构建
- 修复构建
- 修复构建
- 修复构建
- 修复构建
- 修复构建
- 去掉代理

<!-- generated by git-cliff -->
