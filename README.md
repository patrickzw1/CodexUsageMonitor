[简体中文](README.md) | [English](README.en.md)

# Codex Usage Monitor

Windows 原生系统托盘应用，用本地 Codex 记录和官方 `codex app-server` 汇总使用情况。

本项目采用 [MIT License](LICENSE) 开源，可免费使用、修改和分发；保留版权与许可声明即可。

## 当前功能

三个页面共用一条侧栏。新安装默认使用近黑主题，可在设置中切换浅色和中英文。

- **额度总览** 用圆环显示本周剩余比例。剩余至少 50% 显示绿色，不足 20% 显示红色，中间为黄色。时间轴从本期开始向下次重置推进。灰色为已经过的时间，绿色为预计还能使用的时间，红色虚线为额度用尽后需要等待的时间。Plus 在服务器提供有效窗口时另显示 5 小时额度。
- **官方用量** 按日更新，某一天数据异常时保留那天的旧值，其他有效日期正常更新。虚线空柱表示缺少记录，底线表示官方返回了 0。悬停或用方向键查看数值，点击或按空格锁定日期。点「查看明细」展开本月列表，点「官方用量」进入用量分析。
- **请求明细** 默认展开本月最近活跃的会话。点一轮问答查看其中每次请求的模型、输入、缓存、输出、推理和估价。无法确认归属的记录单列为「未归组」。切换「按请求」可按时间逐条查看，支持日期、会话、模型筛选和升降序。
- **本月预估** 按本地自然月从每月 1 日开始累计，跨月首次刷新时切换。选「上月」或「全部日期」可查历史，应用不删除旧记录。合计覆盖整个筛选范围。费用旁的分数是已估价条数与总条数，星号表示只合计了可估价部分。
- **整轮输出均速** 将一次提问至完成期间的全部输出 Token 除以该轮耗时，包含推理和工具等待。例如整轮输出 600 Token、耗时 12 秒，显示为 `50.0 tok/s`。会话视图每轮只显示一次均速，筛选不完整时不显示整轮速度。按请求查看时，整轮计时附在末条关联记录上。缺少可靠计数或时间时显示「—」。
- **用量分析** 先看官方每日趋势、日均和峰值，再看同一时段本机的模型占比、缓存率和 API 估价。点日期或模型查对应请求。模型详情单列无法拆分的 Token。
- 官方总量只累加 `account/usage/read` 的每日返回值。缓存率按缓存输入占所有输入的比例计算。推理属于输出，两项都不会重复相加。
- 启动时读取 OpenAI [Standard 单价](https://developers.openai.com/api/docs/pricing)，离线价格已于 2026-12-16 核对，含 [GPT-6.3 Astra](https://developers.openai.com/api/docs/models/gpt-6.3-astra)。历史记录也按当前价格重估。双档模型按每次请求的全部输入判档，超过 272,000 Token 时整条请求按长上下文价计算。无法判断档位的记录不估价。不含 Fast、缓存写入和区域附加费。
- 只有全部支持模型成功读取时才更新完整价格缓存。定价覆盖率按有单价、且输入、缓存和输出足以计算成本的用量记录统计。其余记录仍计入本机 Token 总量，估价显示「—」。
- 重置卡历史默认折叠，可按月份筛选最近 30 条观察记录，统计发放、使用和过期次数；推测记录与统计覆盖范围均有标注。
- 重置卡详情显示可用次数、授予时间、有效期、最近到期时间，以及本地观察到的发放/使用/过期记录。
- 可在到期前 7 天、3 天和 1 天发送 Windows 托盘通知；同一到期阈值在单次运行中只提醒一次。
- 侧栏设置提供主题、语言、通知、更新检查和开机启动选项。偏好保存在本机，开机启动默认关闭。
- 默认匿名检查本仓库的最新正式 GitHub Release；一次成功检查后的 24 小时内不会重复自动联网，失败后可在后续启动重试，手动检查不受该间隔限制。检查只读取版本和官方发布页地址，应用不会下载更新文件，也不会替换、移动或删除安装目录。有新版本时标题栏提示，用户可打开官方 Release 页面或延后提醒；自动检查可在设置中关闭。
- 启动后每 15 分钟自动刷新；只有 app-server 进程级失败或三个账户方法全部失败才按 15 / 30 / 60 / 120 分钟全局退避，单个方法失败只让对应数据分区回退到历史值；手动刷新有 2 分钟冷却。
- 若服务端返回“有可用重置卡”但暂缺单卡明细，同一轮刷新最多补查 2 次；这些查询仍是只读操作，不会调用模型或消耗 Token。

> “API 等价成本”只是把本地 Token 按公开 API 单价换算的参考值，不代表 ChatGPT/Codex 订阅的实际账单。重置卡的使用或过期历史可能由连续快照推断，界面会标记为“推测”。

## 数据来源与隐私

- 配额、套餐、官方每日总量和重置卡：仅启动本机受信任的 OpenAI Codex 可执行文件并通过标准输入/输出运行 `codex app-server --stdio`，不直接读取或复制 `auth.json`。
- 模型、Token 和整轮计时取自 `%USERPROFILE%\.codex\sessions` 与 `archived_sessions` 下的 rollout JSONL。明细使用本机匿名会话编号。点会话筛选旁的「显示对话名」并确认「仅本次显示」后，才通过本机 `thread/list` 读取标题。旧记录或 API Key 登录可能显示其他账号的本机对话名。显示匹配数量和未能读取的原因，保留编号以区分重名。缺少标题或接口不可用时仍显示编号。标题仅用于本次查看，不入库、不上传。刷新、隐藏窗口、切换页面或点「隐藏对话名」即清除。
- 本地数据库与价格快照：`%LOCALAPPDATA%\CodexUsageMonitor`。
- SQLite 会保存 rollout 来源的哈希标识和解析 checkpoint（其中可能包含本地 session id），以及 quota、重置卡和每日用量元数据；不会保存提示词或会话正文。当前版本默认长期保留这些统计，没有自动保留期或界面内清理按钮；需要清空时，请先退出应用，再删除该目录中的 `usage.db`、`usage.db-wal` 和 `usage.db-shm`。
- 除了启动时访问 OpenAI 官方价格页，不上传本地会话内容。
- 更新检查只访问 `https://api.github.com/repos/patrickzw1/CodexUsageMonitor/releases/latest`，请求不含 GitHub Token，也不会发送 Codex 用量、账号、提示词、会话正文、本地路径或设备标识。应用只缓存最新正式版本号和经过约束的本仓库官方 Release 页面地址；不会在应用内下载 ZIP、创建更新暂存目录或修改安装文件。
- 刷新只执行本地文件扫描和账户/额度读取，不创建模型推理请求，也不消耗模型 Token；它仍会产生少量经过 Codex 身份验证的元数据读取。
- 重置卡提醒只使用服务端返回的 `expiresAt`。如果服务端只返回次数或授予时间，应用不会推算有效期，提醒开关会暂时禁用。

> `account/read`、`account/rateLimits/read` 和 `account/usage/read` 是本机 Codex app-server 的可变协议依赖，不属于本项目能够保证稳定兼容的公开 API。通用 5 小时/每周额度、重置卡、汇总和每日用量会按返回字段判断可用性；方法不存在、空数组、字段变化或进程启动失败时，只把受影响分区标为“不可用”或展示带时间的上次成功值，本地 rollout Token/成本刷新仍会继续。

安全边界：应用不会从任意 `PATH` 目录执行同名程序。环境变量 `CODEX_USAGE_MONITOR_CODEX_PATH` 只接受绝对本地路径，默认候选限制在 Codex 安装/本地复制目录并校验 OpenAI 发布者签名。app-server 单个 stdout JSON 帧上限为 1 MiB 字符，stderr 只保留 64 KiB；各模型官方价格响应各自限制为 2 MiB；rollout 单行上限为 1 MiB，并分批持久化。

## 下载与校验

普通用户可从 [GitHub Releases 最新版本](https://github.com/patrickzw1/CodexUsageMonitor/releases/latest) 下载版本化的 Windows 便携 ZIP 和 `SHA256SUMS.txt`。

应用内只提供更新提醒和官方 Release 页面入口。手动更新时：先关闭旧程序；从官方 Release 页面下载便携 ZIP；将 ZIP 解压到一个新的空目录；再从新目录运行 `CodexUsageMonitor.exe`。不要覆盖解压到旧安装目录。

用户数据和设置位于 `%LOCALAPPDATA%\CodexUsageMonitor`，不需要从旧安装目录复制。旧程序目录以及早期版本可能留下的同级 `.update-backup-*` / `.update-failed-*` 目录完全由用户自行审阅和处理；应用不会自动移动或删除它们。

下载后可在文件所在目录核对 SHA-256（下面以 `0.3.0` 为例）：

```powershell
Get-FileHash .\CodexUsageMonitor-0.3.0-win-x64.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

两处哈希应一致。GitHub 自动生成的 **Source code (zip/tar.gz)** 只是源码快照，不是可直接运行的软件；普通用户应下载 Release assets 中由本项目生成的便携 ZIP。

## 版本规则

项目采用语义化版本号。Git 标签使用 `vX.Y.Z`，构建脚本中的版本号不带 `v`：

- `0.Y.0`：1.0 之前的功能版本；新增用户可见功能、页面或重要数据能力时递增 `Y`。
- `0.Y.Z`：同一功能版本内的修复版本；只包含 Bug、安全、性能、文档或打包修复时递增 `Z`。
- `1.0.0`：产品功能、数据格式和发布流程达到长期稳定状态。
- `X.0.0`（`X >= 2`）：存在不向后兼容的设置、数据格式或核心行为变化。
- 预发布版本使用 `v0.3.0-beta.1` 这类标签，不替代同版本的正式 Release。

## 开发与运行

需要 Windows 10/11 和仓库 `global.json` 固定的 .NET SDK 8.0.424。自包含发布运行时固定为 .NET 8.0.30：

```powershell
dotnet restore src\CodexUsageMonitor\CodexUsageMonitor.csproj -r win-x64 --locked-mode
dotnet build src\CodexUsageMonitor\CodexUsageMonitor.csproj
dotnet run --project src\CodexUsageMonitor\CodexUsageMonitor.csproj -- --show
```

双击打开窗口，重复启动会唤起已有实例。点击窗口外或点最小化可收起到托盘。左键托盘图标重新打开，右键可刷新、访问数据目录或退出。`--hidden` 用于后台启动，`--page=requests` 和 `--page=analysis` 直接进入明细或分析，原有 `models`、`reset`、`history` 页面参数仍可用。

开机自启动默认关闭。用户在侧栏设置浮层开启后，应用只写入当前用户注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下名为 `CodexUsageMonitor` 的独占值，内容为带引号的当前 EXE 绝对路径和 `--hidden` 参数；不会使用 `cmd.exe`、PowerShell、计划任务或管理员权限，也不会读取、覆盖或删除其他软件的启动项。关闭开关只删除该值；软件移动目录后，下次运行会在开关仍启用时把自己的值更新到当前位置。若界面无法关闭，可退出应用后运行：

```powershell
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v CodexUsageMonitor /f
```

Windows 11 使用系统 Desktop Acrylic 和原生圆角；不支持该效果的系统会自动使用对应浅色或暗色的半透明后备界面。

## 便携发布

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1 -Version 0.3.0
```

正式打包拒绝脏工作树。开发中的本地验证必须显式使用 `-Preview`，并建议把输出放在临时目录，避免覆盖已有 `dist`：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1 `
  -Version 0.3.0 -Preview -OutputRoot "$env:TEMP\CodexUsageMonitor-preview"
```

目标电脑无需安装 Python 或 .NET Runtime；解压版本化 ZIP 后直接运行 `CodexUsageMonitor.exe`。目标电脑需要已经登录并能运行 Codex；统计会读取该电脑自己的本地历史。

发布脚本严格执行 locked restore → self-contained 多文件 publish → 可选 Authenticode 签名 → 签名校验 → 文档/许可证/发布运行时 SBOM → ZIP → SHA-256。ZIP 包含完整 EXE、DLL、`.deps.json`、`.runtimeconfig.json` 和原生运行时文件；脚本逐文件验证 publish、打包暂存目录与 ZIP 内容一致，并确认 README、项目 MIT LICENSE、第三方 NOTICE、`licenses/`、release metadata 和 CycloneDX SBOM 均为同一版本。该 SBOM 只描述实际发布的应用、运行时依赖和内嵌字体，不包含未随包分发的测试依赖。

如有签名证书，可传入绝对 `-SignToolPath` 与 `-CertificateThumbprint`；签名发生在压缩和最终哈希之前。没有证书时脚本明确报告 `NotSigned`，不会伪造签名。

当前便携包未做商业代码签名；复制到其他电脑后，Windows SmartScreen 可能首次提示“未知发布者”。确认文件来源后可选择“更多信息 → 仍要运行”。

## 开源与正规发布

可以同时提供源码和可直接使用的 Release。建议的公开发布顺序是：

1. 根目录已经采用 MIT License，源码可以公开使用、修改和分发。
2. 用 GitHub Actions 从版本标签构建，并在 GitHub Releases 同时发布源码、便携 ZIP、SHA-256 校验值和变更记录。
3. 面向普通用户优先提供 Microsoft Store 的 MSIX；Store 会重新签名，最能减少 SmartScreen 拦截。
4. 如果走 GitHub 直装包，使用可信的 Authenticode/Artifact Signing 身份对 EXE 和安装器签名并加时间戳，持续使用同一发布者身份。
5. 不做 UPX 压缩、混淆或静默自更新，并让构建脚本保持公开、可复现。

代码签名能证明发布者和文件完整性，但不能保证新版本第一次下载时绝不出现 SmartScreen 提示；未签名版本更容易被拦截。

## 统计口径

- 官方本月、7 天、30 天及自选区间均使用同一组官方日桶。同一天的新值替换缓存旧值。离线或部分成功时显示缓存来源、覆盖日期和最近成功时间。
- 用量分析按同一区间独立读取 SQLite 中的本机事件。无缓存成本保留原输入、输出和模型组合，把缓存输入按普通输入价计算。两种成本均为公开 API 等价估算。
- 自定义日期区间包含首尾两天，截至最新快照的本地日期。日均仅以官方已返回的天数为分母，明确返回的零算一天，缺日保持空白。
- 官方每日卡右上角可切换列表/趋势图，侧栏首次进入时展示最近 7 天趋势，切换选择在本次运行保留。趋势图按真实日期间隔显示折线和浅色面积，缺失日期断开；悬停或聚焦后用左右方向键、Home/End 查看准确日期与 Token。修改日期后需点击“应用区间”，刷新或切语言不会替你应用待确认的日期；切换图形不会新增数据查询。
- 一条本机记录可能是明确的单次用量、相邻累计读数的区间增量，或首次观测的累计基线。后两类在明细中标注来源。缓存或输出字段缺失时保留空值。
- 查看今天时，当天官方桶缺失可单独显示本机临时统计，官方零值或缓存值始终优先。官方值到达后替换临时显示。
- 本地模型排行、Token 组成、缓存命中和 API 等价成本属于独立的日志样本分析，不是官方总量的拆分；模型占比和定价覆盖率的分母也仅是本地样本。
- 缓存输入是输入 Token 的子集；非缓存输入为 `input - cached_input`。
- 推理 Token 是输出 Token 的子集；可见输出为 `output - reasoning_output`。
- 本地样本总 Token 使用 rollout 原值；缺失时只用 `input + output`，不会再次加上缓存或推理，也不会用于替代官方总量。
- 同一累计快照会按会话与累计计数去重；每个已处理前缀保存 SHA-256 指纹，检测到追加时只有旧前缀指纹匹配才从 checkpoint 继续解析。
- 首次运行可能需要扫描较多历史文件；后续以长度、修改时间和文件身份快速跳过未变化来源，不会每 15 分钟重读全部历史。截断、文件替换、常规原地改写或追加时前缀不匹配会安全重建来源索引；刻意保持“同长度且同修改时间”的原地篡改不会在稳态轮询中主动重读，后续元数据变化时才会被重新验证。
- 全量重建先分批写入暂存表；只有完整解析成功后，才在单一 SQLite 事务中原子替换正式事件与 checkpoint。取消、I/O 异常或进程崩溃会保留上一次完整索引。
- 升级后，可读取的日志会重建会话和轮次索引。旧日志已移走时，仍可查到原先统计，不根据相邻时间推断轮次。整轮计时仅关联同一会话、同一轮次且可核对的计数记录。首响应指首个模型 Token，可能属于推理。区间均速按可测速轮次的总输出除以总耗时计算。
