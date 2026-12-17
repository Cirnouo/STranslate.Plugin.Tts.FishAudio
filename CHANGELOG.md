# 更新日志

本文件记录本项目的重要变更，采用 [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/) 的编排方式和 [SemVer 2.0.0](https://semver.org/spec/v2.0.0.html) 的版本语义。

## [Unreleased]

### Added

- 选择 S3 模型时，表现力和多样性卡片会分别说明该项由服务端自动调节，原有设置会保留。选择 `s3-pro-free` 时，延迟模式卡片还会提示可用选项，或说明为何暂时使用质量优先。

### Changed

- 开发环境统一使用 mise 运行构建、测试和清理任务。构建时会核对安装包中的插件程序集和清单，避免误用上次构建的文件。
- 声音卡片上，支持复制的标题旁会一直显示复制图标。点击标题或图标均可复制完整的声音 ID。
- 搜索选项中的语言按钮改为紧凑的圆角气泡，「全部语言」排在首位。每行按语言名称的宽度自动排列，名称较长时整颗气泡会换行。三种排序方式横向排列。用键盘导航时，控件底部的短线标示焦点。更改语言或排序后立即从第一页刷新，弹窗保持打开。

### Removed

- 移除搜索选项底部的「重置」和「应用」按钮。选择「全部语言」和「相关优先」即可恢复默认条件。
- 移除语速、音量、表现力和多样性的手动输入与滚轮调节。滑条旁的数字改为只读，保留两位小数，去掉语速的 `×` 和音量的 `dB` 后缀。仍可点击轨道或拖动滑块，选中滑条后可用方向键每次微调 0.01。

### Fixed

- 修复重复创建设置页时，旧页面因卡片的鼠标状态监听未解除而持续占用内存的问题。
- 修复声音卡片省略换行后的描述却没有提示的问题。卡片只显示描述的第一个非空行。后续行还有内容或首行显示不全时，行尾会显示 `…`。悬停可查看完整原文。
- 修复从低延迟切换到 `s3-pro-free` 时延迟下拉框显示空白的问题。下拉框会显示质量优先，原先保存的低延迟偏好仍可在支持它的模型中恢复。

## [1.2.2] - 2026-12-03

### Added

- 合成模型新增 `s3-pro` 和 `s3-pro-free`。模型设置提供免费活动与官方价格说明。

### Changed

- 新配置默认使用 `s3-pro-free`。原先保存的旧免费模型会迁移到 `s3-pro-free`，其他有效选择继续使用。
- 两款 S3 模型由服务端管理采样。免费版提供质量优先和平衡延迟模式；切回支持低延迟的模型时，可继续使用保存的低延迟偏好。

## [1.2.1] - 2026-12-02

### Changed

- 喜欢列表会在本机缓存公开声音的卡片详情，重启后可立即显示已缓存的卡片，并在需要时刷新当前页。试听仍在点击后联网获取样本，原有喜欢记录和顺序照常保留。

### Removed

- 从插件的合成模型列表中移除 `s2.1-pro-free`，并移除设置页的推广卡。新配置默认使用 `s2.1-pro`。

### Fixed

- 升级后如果保存的是 `s2.1-pro-free`，插件会保留原设置，直到用户选择可用模型后才允许发起合成，避免自动改用付费模型。有效的已保存模型继续保留。

## [1.2.0] - 2026-11-11

### Added

- 新增本地喜欢列表。点击声音卡片的心形可喜欢或取消喜欢，列表可分页和收起，最新喜欢的声音排在最前。喜欢记录在重启后保留，与 Fish Audio 账号独立。
- 声音搜索支持多选语言，并可按相关度、使用热度或创建时间排序。应用条件时从第一页刷新，翻页沿用上次成功的条件，刷新失败时保留上次结果。
- 声音卡片显示本地化语言标签和创建日期，可展开查看剩余语言，点击声音名称可复制声音 ID。搜索结果可收起。
- 新增 Drama 3 合成模型，以及俄语和土耳其语界面。插件现覆盖 STranslate 的七种界面语言。
- 提供五种语言的详细用户指南、英文贡献指南，以及带免费模型限制的独立 API 探针。
- 离线回归支持按分组、场景或受影响范围运行，并根据运行报告重跑未通过或未完成的场景。PR 与 main 增加提交约定、NuGet 依赖审计和 C#／Actions CodeQL 检查。

### Changed

- 正式朗读改用单次 WebSocket 会话，分段发送文本并边接收边解码播放。长文本可在全部合成完成前开始播放，支持取消，且插件不会自动重试或切换模型。
- 新配置默认使用 PCM，从旧版本升级时保留 MP3 及有效的比特率设置。使用 PCM 时隐藏比特率，切回 MP3 后恢复已保存的值。正式朗读使用 Windows 系统网络及代理设置，搜索、声音详情、余额和试听沿用 STranslate 的 HTTP 网络设置。
- 通过 ID 查询先显示结果卡片，再由用户应用。错误提示会在五秒后自动清除，编辑或重新查询也可清除提示。API Key、搜索和声音 ID 输入框均可就地清空。
- 语速、音量、表现力和多样性支持直接编辑数值，步进统一为 0.01。连续悬停滑条或数值 350 毫秒后，滚轮才调节数值，此前仍可滚动页面。
- 合成模型的显示顺序与默认模型独立，升级时保留有效的已保存选择。响度归一化仅对支持该选项的 S2 系列模型显示和发送，切回支持的模型时恢复已保存的值。
- 升级至 STranslate.Plugin SDK 1.0.15。安装包随附流式播放和试听所需的音频及 MessagePack 依赖。
- 自动发布在标签对应提交上执行完整验证，校验标签、清单版本和安装包身份，在草稿中上传并核对安装包后发布。发布说明采用对应版本的更新日志。

### Fixed

- 修复声音试听无法播放的问题。插件通过 STranslate 的 HTTP 连接下载声音自带的样本并在本地播放，头像上显示加载、取消及播放进度。开始播放后，应用或清除声音、查询、翻页、喜欢或编辑 API Key 均可继续试听，同一声音再次出现时仍可停止播放。（[#2](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues/2)、[#6](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues/6)）
- 修复已配置 API Key 时声音列表和详情仍使用匿名凭据的问题。未配置 Key 时仍可浏览公开声音。更换 Key 后保留现有结果和已选声音，后续查询使用新 Key。
- 修复搜索页码可粘贴非数字及输入越界的问题。页码超过当前可访问上限时立即调回上限，避免把服务端报告的近似结果总数当作可翻页数。
- 修复在 API Key 输入框内键入或清空时，须等失焦才能保存的问题。
- 修复多样性（Top P）为零时部分请求会被服务端拒绝的问题。最低值为 0.05，旧设置中的零值会在升级时调整，表现力仍允许设为零。

## [1.1.2] - 2026-10-01

### Fixed
- 修复新版 `sk-fish-` 前缀加 43 位合法字符的 API Key 被误报“格式不正确”的问题，同时兼容旧版 32 位小写十六进制 API Key（[#1](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues/1)）
- 保留 TTS、启动余额刷新、手动余额刷新和静默余额刷新的网络、空值及格式预检，严格拒绝多余空白、换行和非法字符；声音 ID 继续使用原有格式校验

## [1.1.1] - 2026-09-01

### Changed
- s2.1-pro-free 限时免费期从 2026-08-31 延长至 2026-11-30（UTC 全日可用）；2026-12-01T00:00:00Z 起自动隐藏免费模型并默认 s2.1-pro
- 精简 README 构建说明和免费期提示，保留推荐命令、默认 Debug 说明及详细模型时间表

## [1.1.0] - 2026-07-24

### Security
- 试听音频 URL 仅允许 Fish Audio/R2 HTTPS 地址，拒绝本地路径、HTTP、localhost 和非预期 host
- 封面缓存下载改为 10 秒超时、有界流式读取，单张图片最多缓存 256 KiB，且只落盘有效图片响应

### Changed
- 按 Configuration、FishAudio、Lifecycle、Caching、Runtime 和 Presentation 重组内部职责；`SettingsViewModel` 保留现有 XAML facade、公共绑定和命令，原有 129 个回归场景继续按原顺序运行
- 构建脚本默认执行 Debug 构建并在构建前清理全部仓库、插件项目与测试项目中间目录；移除 `-Configuration` 参数，改用单一 `-Release` 开关，推荐发布命令统一为 `.\build.ps1 -Release -Clean -Test`；Release 输出隔离到 `.artifacts\Release`，避免自动打包混入旧 Debug 文件；`-Clean` 会在构建及回归测试结束后（包括失败路径）清理中间产物，并保留已复制到仓库根目录的 `.spkg`
- 设置页账户余额行改为始终可见，未加载时显示本地化“点击刷新”占位；插件启动时会静默预取余额，请求期间锁定 API Key，失败仅安全记录日志且不显示延迟
- s2.1-pro-free 限时免费期从 2026-07-24 延长至 2026-08-31（UTC 全日可用）；2026-09-01T00:00:00Z 起自动隐藏免费模型并默认 s2.1-pro
- 设置存储新增 `SchemaVersion=1` 和插件自有 JSON 迁移/规范化，兼容全部 v1.0.x 配置并按字段保留有效值；受支持版本会清理旧字段、未知字段和重复普通字段，重复版本号或未来版本则进入只读保护以保留宿主文件
- 启动配置规范化新增数值步进对齐：速度、温度和 Top P 按 0.05，音量按 0.1 使用中点远离零规则吸附到最近刻度
- 已选声音与搜索结果试听会解析签名 URL 的 `X-Amz-Date`/`X-Amz-Expires`，未进入到期前 30 秒刷新窗口时直接播放；即将过期时使用 `dummy` token 和 15 秒超时刷新详情，已选声音保存完整缓存，搜索结果原位更新试听链接及卡片元信息
- `SettingsViewModel` 拆出试听播放和封面缓存显示/清理两个内部职责边界，保持现有 XAML 绑定属性与命令名称不变

### Fixed
- API Key 与余额忙碌状态改为共享门控计数和锁外单发布者收敛，修复启动刷新、手动刷新和 TTS 并发完成时可能提前解锁输入、属性事件跨线程等待时死锁、或 setter 异常丢失待发布状态的问题
- 声音搜索、按 ID 查询和启动已选声音刷新统一使用 15 秒超时；仅 HTTP 404 映射为声音未找到，其他请求失败保持可诊断
- 新请求、声音切换、清除声音、重复停止、重初始化或 Dispose 会取消并淘汰相关后台请求；启动声音刷新还会在同一设置事务和最终 UI 应用时复核请求声音 ID，即使 HTTP 层忽略取消，迟到结果也不会回写 UI/设置、保存过期缓存或启动播放
- 启动模型规范化或已选声音刷新与设置页首次构造并发时，运行时提交会轮换设置发布凭证，使提交前捕获的旧设置快照自动重试；在线截止时间检查期间即使用户已改选合法付费模型、无需再次改值，模型策略事务仍会完成并刷新可用模型与推广状态，避免配置或界面保留过期模型信息
- 试听在请求和播放前检查本地网络；过期链接刷新失败不再回退旧 URL，并显示联网状态相关的刷新失败提示；最新详情无有效样本或仍返回即将过期的链接时不会启动播放，媒体加载失败继续提供联网状态相关的本地化提示
- 重初始化会先声明新代次，并通过设置存储统一门控、独立运行时快照和逐周期写租约串行旧保存、配置加载、提交与新状态发布；过期代次不会再加载或规范化保存，构造或启动元数据保存失败不会改写运行时/宿主配置，新状态发布时会立即淘汰旧余额结果，迟到的旧 ViewModel/启动任务也无法覆盖新周期配置；加载期间旧周期仍可用，失败会恢复旧周期写权限，跨周期旧 TTS 会继续由同一原周期的 Context、Settings、ViewModel 和原 AudioPlayer 完成，不会使用或影响新周期

## [1.0.5] - 2026-06-27

### Changed
- 滑动条拖动气泡改为使用与右侧数值相同的小数精度
- 上下文关联说明补回“保持声音一致性”的用途，同时继续明确仅使用同一次合成音频的前序片段
- 4 个 README 翻译版本同步当前中文 README，并对齐插件内本地化控件名称

## [1.0.4] - 2026-06-26

### Changed
- GitHub Release 标题改为直接使用 tag 名称，与既有发布标题保持一致
- README 与 4 个翻译版本重新对齐到同一份源内容，并按语言本地化购买积分路径
- `STranslate.Plugin` SDK 升级到 `1.0.12`
- API Key 输入改为即时保存；启动不再校验余额，也不再显示“已验证并应用”状态
- TTS、手动刷新余额和 TTS 后静默刷新余额统一使用联网状态、空值和 32 位小写十六进制格式预检；请求超时显示本地化提示并记录日志
- API Key 输入框在 TTS 和刷新余额请求期间临时锁定，防止请求过程中修改
- 余额刷新延迟图标改为三段阶梯矩形
- 合成模型新增 `s2.1-pro-free` 和 `s2.1-pro`；免费期内默认 `s2.1-pro-free`，2026-07-24 UTC 起自动隐藏免费模型并默认 `s2.1-pro`
- 启动时会规范化异常的结构化配置值（模型、延迟、MP3 比特率和数值范围），但不会静默清空 API Key 或声音 ID
- 启动时会静默刷新已选声音元数据；失败时保留现有缓存
- 设置页新增一次性 s2.1-pro-free 推广卡，使用本地图片资源和固定宽高比占位；点击卡片会切换到免费模型并定位到合成模型设置，只有点击关闭按钮才会永久隐藏
- 响度归一化设置在 `s1` 模型下改为显示但禁用，避免模型切换时设置项消失
- 上下文关联说明改为明确仅关联同一次合成音频的前序片段，避免误解为会使用之前生成的其他音频
- README 补充声音社区介绍，并优化搜索声音和通过 ID 设置声音的操作说明

### Fixed
- `s1` 合成模型请求不再发送支持模型专用的 `prosody.normalize_loudness` 参数，切回支持模型时仍保留原设置值
- 搜索翻页失败时不再提前更新页码或清空当前结果
- 余额刷新延迟图标三段矩形底部对齐

### Removed
- 移除 API Key 确认按钮、Enter 确认绑定、验证状态 UI 和运行期验证状态

## [1.0.3] - 2026-05-07

### Added
- GitHub Actions 标签发布工作流：推送 `v*` tag 时自动执行 Release 构建、回归测试、提取对应版本的 Changelog 片段，并发布 GitHub Release
- 所有带确认语义的设置页输入框支持聚焦时按 Enter 执行确认：API Key 确认、声音名称搜索、声音 ID 提交；分页输入保留 Enter 提交
- API Key 验证新增内联等待/成功状态：等待响应中使用中性提示，验证成功显示"已验证并应用"
- `build.ps1` 新增 `-Test` 选项，可在构建和打包后顺序执行回归测试
- 新增本地 `.claude/rules/` 项目规则文件（本地配置，不纳入 Git 跟踪）
- 新增 API Key 状态流行为测试，覆盖启动验证成功提示和编辑草稿不清空已应用状态
- 新增声音封面图本地缓存：`cover_image` 以 `<声音 ID>.jpg` 保存到插件缓存目录 `cover_images`
- 设置页"其他"新增缓存占用显示和"清理缓存"按钮
- 新增封面缓存行为测试，覆盖命中、未命中创建、清理和大小格式化
- 新增缓存大小磁盘扫描测试，覆盖内存索引外的 `cover_images` 文件变化
- 新增清理缓存命令状态测试，覆盖忙碌禁用、超时恢复和旧任务晚完成保护

### Changed
- 版本号更新为 1.0.3，配套发布流程切换为 GitHub Actions 自动发布
- Release notes 改为只使用 `CHANGELOG.md` 中对应版本区段，而不是整个文件
- 账户余额显示在数值后追加美元符号
- 声音搜索按钮改为仅显示放大镜图标，并通过悬停提示显示"搜索"
- 声音名称搜索占位文本改为"输入声音名称"
- 固定声音选择两个入口的初始高度，避免切换"搜索"/"通过 ID"时下方"模型"分组上下跳动
- 启动时已保存 API Key 验证成功后同样显示"已验证并应用"
- API Key 输入框编辑或失焦不再清空已应用提示和账户余额；只有触发确认提交时才清空旧状态并使用提交内容重新验证
- 搜索结果和已选声音封面图优先使用本地缓存，未命中时先显示 CDN 图片并在后台创建缓存
- 清理缓存入口由垃圾桶图标按钮改为显式文本按钮，提高可发现性
- 缓存占用显示改为每次扫描 `cover_images/*.jpg` 计算真实大小，避免清理失败或外部文件变化后显示过期数值
- 清理缓存改为后台执行，处理期间按钮显示旋转等待提示并暂时禁用；超过 10 秒未完成时自动恢复按钮并提示可稍后重试
- README 更新为当前设置项和回归测试命令，推荐使用 `.\build.ps1 -Clean -Test`

## [1.0.2] - 2026-05-06

### Added
- 声音试听系统：带圆形进度环的试听按钮，使用 MediaPlayer 追踪真实播放进度
- 试听状态按声音 ID 同步，展示区和搜索结果中的同一声音始终显示相同的播放/停止状态和进度
- 支持试听中途切换：点击另一个声音的试听按钮即可无缝切换
- 声音选择区采用选项卡布局：搜索（默认）和通过 ID 两种入口二选一
- 通过 ID 面板：输入声音 ID 后点击"设为声音"按钮进行显式验证，支持粘贴按钮
- 展示区显示声音描述（description），限制两行高度
- 搜索结果卡片显示声音描述
- 搜索分页支持可编辑的页码输入，回车跳转到指定页
- 显示搜索结果总数（首次搜索前隐藏结果数和分页控件）
- API Key 粘贴按钮和确认按钮：输入框右侧新增从剪贴板粘贴和确认验证的图标按钮
- API Key 格式验证：点击确认按钮时检测 32 位十六进制格式，格式正确后调用 API 验证；格式错误内联显示，API 错误通过 Snackbar 显示（与刷新按钮一致）
- API Key 持久化仅通过确认按钮：验证通过写入配置，验证失败写入空值；Dispose 不再处理 API Key
- 声音搜索和通过 ID 查询不再依赖有效 API Key（无有效 Key 时使用 dummy token）
- 通过 ID 设置声音时增加 32 位十六进制格式校验，格式不正确时跳过 API 调用
- 新增可配置项：MP3 比特率（64/128/192 kbps）和上下文关联（condition_on_previous_chunks）
- 搜索分页页码输入框限制为纯数字输入，支持失焦提交（LostFocus 触发跳转）
- 延迟文本临时显示：刷新后显示 4 秒自动隐藏，带延迟图标
- 上一页/下一页按钮在边界页自动隐藏
- 点击空白区域可使文本框失焦（WPF 行为修正）
- `docs/DESIGN_DECISIONS.md`：采用 ADR 格式记录各业务行为的设计原因
- 5 语言新增多个本地化 key（Tab_Search, Tab_ById, Selected, NoResults, Prev, Next, SetVoice, ApiKey_InvalidFormat, ApiKey_Invalid, Paste, Confirm, VoiceId_InvalidFormat, ConditionOnPreviousChunks 等）

### Changed
- **术语重命名**：用户界面中"模型"→"声音"，"引擎"→"模型"
  - 分组标题：模型 → 声音，语音合成引擎 → 模型
  - 当前模型 → 已选声音，模型 ID → 声音 ID，搜索模型 → 搜索声音
  - 合成引擎 → 合成模型，随机模型 → 随机声音
  - 未找到该模型 → 未找到该声音
  - 响度归一化描述：仅 S2-Pro 引擎 → 仅 S2-Pro 模型
- 展示区布局重构：头像(48px) + 名称/描述/作者 + 试听按钮 + 清除按钮
- 声音 ID 输入从原来的内联 TextBox + 500ms 防抖自动查询改为独立面板 + 显式提交，去除冗余标签；确认按钮改为勾号图标
- 声音 ID 输入框字体改为系统默认（去除 Consolas），与搜索输入框保持视觉一致
- API Key 状态机从 5 状态枚举简化为单一 `bool IsApiKeyValid`，中间状态仅作临时报错提示
- API Key 验证从每次修改自动触发改为用户点击确认按钮时触发；确认按钮不再显示延迟
- 试听按钮停止图标从暂停（双竖线）改为终止（填充方块），匹配实际行为
- 分页控件从 DockPanel 改为 Grid 布局，页码指示器始终居中
- 搜索面板从可折叠改为选项卡切换（始终可见）
- 延迟模式选项文本：低延迟优先 → 低延迟（zh-cn/zh-tw/ko）；改用 XAML DynamicResource DataTrigger 替代 LatencyDisplayConverter，确保语言切换时实时更新
- 随机声音标题改用 XAML DynamicResource DataTrigger 替代 ViewModel GetTranslation，确保语言切换时实时更新
- 表现力描述更新：添加"越低一致性越强"
- 文本规范化描述更新：自动将数字、单位符号等内容转换为可读的文本
- 上下文关联描述更新：使用前序音频作为上下文以保持声音一致性（对齐 API 文档）
- 合成模型描述：S2-Pro 推荐 → 推荐 S2-Pro
- 音量配置项去除冗余描述
- API Key 不再在每次字符输入时自动保存，改为通过验证状态机控制
- 启动时仅在 API Key 格式有效时才发起信用额度检查
- CachedVoiceInfo（原 CachedModelInfo）新增 Description 字段
- VoiceSearchItem（原 ModelSearchItem）新增 Description、IsBeingPreviewed、PreviewProgress 字段，继承 ObservableObject
- SettingsViewModel 移除旧的 PlaySampleCommand/IsPlayingSample，改用基于 MediaPlayer 的试听系统
- 5 语言 README 和 plugin.json 描述更新为新术语
- CLAUDE.md / AGENTS.md 新增 Terminology 段落和更新的 Key Behaviors
- **内部重命名**：Settings 配置字段和 ViewModel 属性与新术语对齐
  - `Settings.ReferenceId` → `Settings.VoiceId`
  - `Settings.CachedModel` (CachedModelInfo) → `Settings.CachedVoice` (CachedVoiceInfo)
  - ViewModel: `CachedModelId/Title/Description/CoverUrl/Author/SampleUrl/TaskCount` → `CachedVoice*`
  - ViewModel: `ApplyCachedModel()` → `ApplyCachedVoice()`
- 新增配置迁移机制：`Settings.Migrate()` 在 `Main.Init()` 中检测旧字段名并自动迁移

### Removed
- `ApiKeyState` 枚举（5 状态），改用单一 `bool IsApiKeyValid`
- SettingsViewModel 中的 `EvaluateApiKeyFormat()`、`GetApiKeyStatusText()`、`CommitValidApiKey()` 方法
- `LatencyDisplayConverter`（被 XAML DataTrigger + DynamicResource 取代）
- SettingsViewModel 中的 _suppressModelLookup / _modelLookupCts / LookupModelAsync（被显式提交取代）
- IsSearchPanelVisible / ToggleSearchPanelCommand（被选项卡模式取代）
- PlaySampleCommand / IsPlayingSample（被试听系统取代）

## [1.0.1] - 2026-04-29

### Added
- 未设置模型 ID 时，当前模型卡片显示本地化的"随机模型"标题，替代空白状态
- 5 语言新增 `RandomModel` 本地化 key（zh-cn/zh-tw/en/ja/ko）
- 延迟模式显示名本地化（质量优先 / 平衡 / 低延迟优先），替代硬编码中文
- 当前模型卡片显示使用次数（TaskCount）
- 当前模型卡片增加试听按钮和清除按钮
- 模型 ID 输入框旁增加搜索图标按钮
- 模型搜索结果显示模型 ID、作者和使用次数
- README 全部 5 个语言版本新增 API 余额购买入口说明和 billing URL
- docs/api-tts.md 新增省略 reference_id 的实测结果和余额扣除延迟说明

### Changed
- 当前模型卡片布局重构：信息区（封面+文本）移至 Description，操作按钮移至右侧
- CachedModelInfo 精简：移除冗余字段 Id、AuthorAvatar、SampleText，新增 TaskCount
- ApplyCachedModel 判断条件从 Id 改为 Title
- CachedModelId 取自 ReferenceId 而非 CachedModelInfo.Id
- 清除按钮和使用次数可见性绑定从 CachedModelTitle 改为 CachedModelId
- 搜索结果卡片按钮增加 MinHeight/Padding 统一样式
- 刷新按钮与延迟文本布局调整（按钮在前，延迟在后）
- 截图更新为最新 UI
- plugin.json 版本号更新至 1.0.1

### Removed
- SettingsViewModel 中硬编码的 GetLatencyDisplayName 方法（改用 LatencyDisplayConverter + 本地化资源）
- FishAudioApi.BuildAvatarUrl 方法（未使用）
- ModelSearchItem 中的 SampleText、AuthorAvatar 字段（未使用）

## [1.0.0] - 2026-04-27

### Added
- Fish Audio TTS 语音合成（MP3 192kbps）
- S2-Pro / S1 引擎选择
- 模型搜索、浏览、试听与选择（分页，每页 6 条）
- 手动输入模型 ID 自动验证并获取模型信息（500ms 防抖）
- 韵律控制（语速、音量 0.1dB 精度、响度归一化）
- 生成参数调节（表现力、多样性、延迟模式、文本规范化）
- 延迟模式中文显示（质量优先 / 平衡 / 低延迟优先）
- 账户余额显示与 API 延迟检测
- 本地缓存选中模型信息
- 响度归一化仅在 S2-Pro 引擎时显示
- 5 种语言界面支持（zh-cn/zh-tw/en/ja/ko）
