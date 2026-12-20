# 验证记录

记录日期：2026-12-20（Asia/Shanghai）。当前版本 `0.1.5-preview.1`。以下分别记录本次在开发机执行的验证事实，以及首次推送到 GitHub 后的真实云端流水线结果。

## 环境

- .NET SDK：系统默认 `dotnet --version` 为 11.0.100，已安装 10.0.103 与 11.0.100。`build.config` 的 `DOTNET_VERSION=10.0.100` 是最低版本，本地系统 SDK 已满足所以脚本沿用它；GitHub Actions 中使用 `actions/setup-dotnet@v6` 安装 `10.0.100`。项目目标为 `netstandard2.0;net10.0`（测试与现代目标运行于 `net10.0`）。
- 依赖：本地构建使用同级 `Scorpio.Core` 源码，默认项目模式。当前 nuget.org 最新公开的 `Scorpio` 为 0.1.2，0.1.5 尚未公开发布；包模式验证使用工作区本地 feed `.local-feed015/` 中已有的 `Scorpio 0.1.5` 与 `Scorpio.Utilities 0.1.5`，未修改这些包。完整工作区之外的 CI 由 workflow 克隆公开的 `Scorpio.Core` `v0.1.5` tag 提供同级源码。
- 仓库从零新建，迁移实现不修改旧 `scorpio`、`Scorpio.Core`、`Scorpio.Auditing` 或 `Scorpio.Aspect`。旧单体中的 EventBus/Auditing 等耦合组件未带入本包，旧工程不能仅替换包版本后继续使用；新 API 与调用方迁移见 [README](../README.md) 的“从旧版迁移”。

## 构建与测试

| 检查 | 结果 |
| --- | --- |
| 本地默认入口 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false` | 退出 0；Clean → Build → Test → ReportGenerator；源码项目（`netstandard2.0;net10.0`）与测试项目（`net10.0`）构建 0 warning / 0 error；43 个测试全部通过；生成 OpenCover 覆盖率文件与 `.coverreports/index.html`；本地没有打包或发布，Sonar/Package/Publish 未进入依赖链 |
| 首轮构建脚本适配 | 模板直接从 `.sln` 集合循环；本仓库没有 `.sln`，最初 `Test` 任务报 `No OpenCover coverage reports were produced under ./TestResults.`。已改为 `Test` 遍历 `test/**/*.csproj`、`Package` 遍历 `src/**/*.csproj`，随后默认流水线通过 |
| 测试期望校正 | 新增取消测试曾断言 `HandlerThrownOperationCanceledException_IsPropagatedUnchanged` 得到同一个 `OperationCanceledException` 实例；实测 async `Task` 边界会将 `OperationCanceledException` 包装为 `TaskCanceledException`（`CancellationToken` 不变，后续处理器不执行）。已将测试改名为 `HandlerThrownOperationCanceledException_RemainsCanceledAndStopsFollowingHandlers` 并断言取消令牌与后续调用次数，未改库的异常语义以迎合错误测试 |
| GitHub Actions `push main` 默认入口模拟（`GITHUB_ACTIONS=true`、`GITHUB_EVENT_NAME=push`、`GITHUB_REF=refs/heads/main`、run 101，无令牌/密钥） | 退出 0；Clean → Sonar（无 `SONAR_TOKEN`，日志明确警告跳过并回退）→ Build → Test → ReportGenerator；0 warning / 0 error，43 个测试通过；`artifacts/` 没有包，未发布 |
| GitHub Actions tag `Package` 模拟（`GITHUB_REF=refs/tags/v0.1.5-preview.1`、run 42、`--target=Package --openCoverage=false`，无令牌/密钥） | 退出 0；Clean → Sonar 无令牌回退 Build+Test → ReportGenerator → Package；0 warning / 0 error，43 个测试通过；生成 `artifacts/Scorpio.EventBus.0.1.5-preview.1.nupkg` 与 `...snupkg` |
| GitHub Actions tag 默认入口模拟并推送临时本地目录源（`GITHUB_REF=refs/tags/v0.1.5-preview.1`、run 102、`--openCoverage=false`，`NUGET_API_KEY` 为临时测试假值、`NUGET_SOURCE` 与 `NUGET_SYMBOL_SOURCE` 指向本次临时目录） | 退出 0；Clean → Sonar 无令牌回退 Build+Test（Release）→ ReportGenerator → Package → Publish；43 个测试通过；生成 `0.1.5-preview.1` 的 `.nupkg` 与 `.snupkg`；普通包已推送到临时目录源。日志含 `已推送包。`，临时密钥未出现在日志中；本地目录源只保留 `.nupkg`，不保存 `.snupkg` |
| GitHub Actions `push dev` 默认入口模拟并推送临时本地目录源（`GITHUB_REF=refs/heads/dev`、run 103） | 退出 0；Clean → Sonar 无令牌回退 Build+Test（Release）→ ReportGenerator → Package → Publish；43 个测试通过；包版本按每日规则变为 `0.1.5-preview.1-dev.103`，`.nupkg` 与 `.snupkg` 生成成功，临时目录源收到 `Scorpio.EventBus.0.1.5-preview.1-dev.103.nupkg`；日志不含临时密钥 |
| GitHub Actions `push main` 真实运行（run `50627586528`，job `156218888025`，提交 `c69cb92`，`status=completed`、`conclusion=success`） | 全部步骤成功：检出、安装 .NET SDK `10.0.100`、克隆 `Scorpio.Core` `v0.1.5` 到同级目录、`build.ps1` 默认入口、上传测试与覆盖率产物。日志确认真实 `Release` 构建成功、43/43 个测试通过（0 失败、0 跳过），并实际执行了 SonarCloud 扫描。仅上传 `test-results-1-1`（约 1.04 MB），没有包产物，也未发布；符合 `main` 只构建和测试的设计 |

注意：以上 `NUGET_SOURCE` 都是本次验证创建的临时本地目录，不是 nuget.org、MyGet 或团队源。模拟只验证环境识别、版本后缀、打包、命令参数与推送流程；不能替代真实凭据、真实源或云端运行。

本地默认构建和模拟构建的日志均显示 0 warning / 0 error。真实 GHA 运行开启了 SonarCloud 分析器：源码构建输出 `Build succeeded.`、`27 Warning(s)`、`0 Error(s)`，测试构建输出 `12 Warning(s)`、`0 Error(s)`；警告是 Sonar 规则对未修改的 Core 源码与本次 EventBus 源码的静态分析提示（例如 `S8970`、`S2325`、`S3246`），不是编译失败，也不表示本地与云端的构建结果相互矛盾。这些非阻塞警告没有在本次迁移中逐一整改。

### 包内容

解包核对 tag 模拟生成的 `.nupkg` 的 `.nuspec`：

- id `Scorpio.EventBus`；version `0.1.5-preview.1`；authors `Zidan.Wang`；license MIT；copyright `Copyright © Pluto Studio 2015-2026`；readme `README.md`；projectUrl `https://project-scorpio.github.io/Scorpio.EventBus/`；repository type `git`、url `https://github.com/project-scorpio/Scorpio.EventBus`。
- dependency group `net10.0`：只有 `Scorpio` `0.1.5`；dependency group `.NETStandard2.0`：`Scorpio` `0.1.5` 与 `Microsoft.Extensions.DependencyInjection.Abstractions` `3.1.31`。均带 `exclude="Build,Analyzers"`（NuGet pack 默认行为）。
- 未包含旧 `Scorpio.RabbitMQ`、`Scorpio.Auditing`、Aspect 等无关依赖或旧事件错误处理/信封类型。包中包含 README 与 `lib/` 资产。

### 隔离包模式验证

在仓库外临时副本中删除全部 `bin` / `obj` / `artifacts` / `.dotnet` / `tools`，副本没有同级 `Scorpio.Core`；把本地 `.local-feed015` 加入**副本**的 NuGet 源，设置全新 `NUGET_PACKAGES` 缓存，执行：

```powershell
dotnet restore .\test\Scorpio.EventBus.Tests\Scorpio.EventBus.Tests.csproj -p:UseLocalProjectReferences=false
dotnet test .\test\Scorpio.EventBus.Tests\Scorpio.EventBus.Tests.csproj -c Release --no-restore -p:UseLocalProjectReferences=false
```

结果：还原退出 0；Release 构建成功；43/43 测试通过；生成的 `project.assets.json` 列出 `Scorpio/0.1.5` 与 `Scorpio.Utilities/0.1.5`（不是项目引用），全新包缓存中存在还原得到的 `scorpio/0.1.5`。这确认仓库在没有 Core 源码或 Core 包未公开发布时仍可通过显式包源构建消费锁定版本的 `Scorpio`。

### 独立本地包安装 smoke

在仓库外创建独立 `net10.0` 控制台工程 `Consumer`，只通过 `PackageReference Include="Scorpio.EventBus" Version="0.1.5-preview.1"` 引用本次生成的包（加正常公开的 `Microsoft.Extensions.DependencyInjection` `10.0.0` 用于宿主），NuGet 源为本次 `artifacts/` 本地目录 + `.local-feed015` + nuget.org，使用全新包缓存。没有添加任何 `ProjectReference` 或 Core 源码路径。

- `dotnet build -c Release`：0 warning / 0 error，退出 0。还原结果包含 `Scorpio.EventBus/0.1.5-preview.1`、`Scorpio/0.1.5`、`Scorpio.Utilities/0.1.5` 与 DI 包。
- 应用定义 `OrderPaid` 事件与实现 `IEventHandler<OrderPaid>` 的处理器，调用 `services.AddScorpioEventBus(); services.AddEventHandler<OrderPaid, OrderPaidHandler>();`，解析 `IEventBus` 并 `await bus.PublishAsync(new OrderPaid("ORD-1001"));`。`dotnet run -c Release --no-build` 退出 0；输出 `HANDLED=ORD-1001`，`CONSUMER_OK=True`（处理器调用 1 次、收到同一订单号），并输出解析加载的 `Scorpio.EventBus.dll` 与 `Scorpio.dll` 路径。

这个 smoke 证明新包能被独立应用安装、还原，并通过真实 DI 容器发布事件给显式注册的处理器；它不等同于所有目标框架、所有宿主或发布到公共源后的安装测试。

## 测试覆盖的行为

43 个测试覆盖：公共 API 契约（接口/模块/扩展方法/不可变数据与参数校验）；DI 注册幂等与显式注册；Transient/Scoped/Singleton 的生命周期、独立 scope、释放与不同发布者隔离；DI 顺序先于手动订阅、同发布顺序 `await`、快照与之后新增/退订、精确事件类型匹配；并发发布、线程安全、订阅与释放竞争；处理器同步抛错、异步故障、取消、null Task、后续处理器不执行、不重试不包装；发布前/中/后的取消与合作式语义；内联重入与不递归多态；手动 `Subscribe` 实例与委托的释放责任及重复退订。

## 2026-12-20：覆盖率口径与 SonarCloud 修正

- **根因**：CI 将 `Scorpio.Core` `v0.1.5` 检出到 `D:\a\Scorpio.EventBus\Scorpio.Core`，SonarScanner 以父目录为项目根，把外部 Core 与 CI 脚本也计入新代码。原报告混合了自身实现、Core 与 PowerShell 脚本。
- **修改**（提交 `c0265ba`）：`coverlet.runsettings` 只包含 `[Scorpio.EventBus]*` 并排除同级 Core 与测试；ReportGenerator 只聚合 `+Scorpio.EventBus`；Sonar 排除 `**/Scorpio.Core/**` 与构建脚本，并只在非 `main` 分支附加 `sonar.branch.name`。这些排除只针对外部依赖和 CI 脚本，不排除自身产品代码。
- **本地验证**：`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false` 退出 0；43 tests 全部通过；ReportGenerator 只输出 4 个类/4 个文件的 `Scorpio.EventBus` 覆盖率。ReportGenerator 汇总行覆盖 `140/144 = 97.2%`、分支覆盖 `45/48 = 93.7%`（未覆盖 4 行）。
- **真实 CI**：提交 `0ea6ad0` 的两轮 `workflow_dispatch` 均成功（[run 50632627404](https://github.com/project-scorpio/Scorpio.EventBus/actions/runs/50632627404)、[run 50633068992](https://github.com/project-scorpio/Scorpio.EventBus/actions/runs/50633068992)）。第二轮日志确认 `Passed: 43`、`Failed: 0`、`ANALYSIS SUCCESSFUL`，并正常上传覆盖率产物。
- **SonarCloud 最终结果**（`project-scorpio_Scorpio.EventBus`，`branch=main`）：修复代码提交 `0ea6ad0` 的分析时间 2026-12-20T13:48:37Z；移除临时治理工作流并补充本文档后的最新提交 `38200c7` 于 2026-12-20T13:53:16Z 重扫，指标相同。最新 `main` 分支质量门禁 `OK`，`coverage=96.6%`、`line_coverage=98.0%`、`branch_coverage=93.8%`、`uncovered_lines=2`、`lines_to_cover=99`、`ncloc=474`；项目唯一分支为 `main` 且 `isMain=true`。门禁核对的是 4 个新代码评级/安全热点条件（均 OK），没有把历史误归为 `master` 或重复计入外部 Core；61 个代码异味不阻断门禁，`vulnerabilities=0`、`bugs=0`。
- **说明**：SonarCloud 与 ReportGenerator 对可执行行的统计口径不同，因此 `98.0%` 与 `97.2%` 不要求逐位相等；两者均只统计本仓库产品代码。修复了覆盖率报告范围与 Sonar 分支/安全归因，未为覆盖率阈值编写追加测试，也未改动 `Scorpio.Core`、旧 `scorpio` 或其他仓库的产品代码。

## 未执行 / 发布前仍应做

- 已完成真实 `push main` 的 GitHub Actions 运行；真实 PR 到 `main` / `dev`、云端 `dev` 或 tag 触发后的打包与发布流程尚未实际触发，本地模拟不能替代这些云端场景。
- 真实运行的环境已提供 `SONAR_TOKEN`（日志中为掩码，仓库级 `gh secret list` 无记录）。首次扫描（run `50627586528`）因外部 Core 与 CI 脚本被计入，门禁为 `ERROR`（新代码安全评级 `D`、新代码覆盖率 `18.9%`）；该历史结果已由上面的 2026-12-20 修复取代。无令牌时本地 Sonar 步骤跳过并回退构建测试的行为仍由本地模拟覆盖。
- 未向 nuget.org、MyGet 或团队任何真实源推送；未验证真实凭据权限、重复包冲突、回滚、发布后的公共源安装升级或 `.snupkg` 在真实符号服务器的可用性。
- `build.sh` 未在 Bash 中实跑；本次 Windows 验证使用 Windows PowerShell 5.1 执行 `build.ps1`。`build.cmd` 包装未单独实跑。
- 未执行性能基准、长时间压力/内存泄漏、进程崩溃、Outbox/持久化/跨进程投递测试；按设计本库不提供这些可靠消息基础设施。
