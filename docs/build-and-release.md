# 构建、版本与发布

本文说明 `Scorpio.EventBus` 的本地构建、覆盖率、版本号和 GitHub Actions 发布流程。当前是独立新仓库的预览阶段，版本为 **`0.1.5-preview.1`**，尚未发布到公共 NuGet 源。本地构建、模拟 CI 与打包验证见[验证记录](verification.md)。

## 入口与参数

需要一个可执行的 PowerShell（Windows PowerShell 5.1 或 PowerShell 7）或 Bash。`build.ps1` 把 `build.config` 中的 `DOTNET_VERSION=10.0.100` 作为最低版本：系统中当前的 `dotnet --version` 已满足时沿用系统 SDK；缺失或过旧时才把该版本安装到仓库本地 `.dotnet/` 并临时放到 `PATH` 前面，不会修改系统级 SDK。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --target=Build --configuration=Release
```

如果本机 PowerShell 执行策略已允许本地脚本，也可以直接运行 `./build.ps1 --openCoverage=false`。

```bash
./build.sh --openCoverage=false
```

`build.cmd` 只是 `build.ps1` 的 Windows 包装，参数同样转发给 Cake。脚本先读取 `build.config`，再执行 `dotnet tool restore`、`dotnet-cake --bootstrap` 和 `build.cake`。工具版本固定在 `.config/dotnet-tools.json`：Cake 6.2.0、ReportGenerator 5.5.11、SonarScanner 12.2.0。

Cake 参数使用 `--target=...`、`--configuration=...` 形式；`--configuration` 未指定时，本地为 `Debug`，CI 为 `Release`。

| 目标 | 本地显式调用 | GitHub Actions | 作用 |
| --- | --- | --- | --- |
| `Clean` | 运行 | 运行 | 清理 `src` / `test` 的 `bin`、`obj`，以及 `artifacts/`、`TestResults/`、`.coverreports/` |
| `Build` | 运行 | 由 Sonar 阶段调用 | 按项目依次构建 `src/**/*.csproj`、`test/**/*.csproj`；本地默认 `Debug`，CI 为 `Release` |
| `Test` | 运行 | 由 Sonar 阶段调用 | 用 `net10.0` 运行 `test/**/*.csproj`，收集 OpenCover 覆盖率并生成 HTML 报告 |
| `Sonar` | 跳过 | 运行 | 有 `SONAR_TOKEN` 时执行 begin → Build/Test → end；没有令牌时记录警告并回退为 Build/Test |
| `Package` | 跳过 | 仅 tag 或 `dev` 分支且非 PR 时运行 | 打包源码项目到 `artifacts/*.nupkg` 与 `*.snupkg` |
| `Publish` | 跳过 | 仅 tag 或 `dev` 分支且非 PR 时运行 | 把已生成的包推送到 NuGet 源 |
| `Default`（默认） | 运行 Clean → Build → Test 及报告 | 运行 Sonar（随后按条件 Package/Publish） | 根 `build.cake` 的默认依赖入口 |

本地默认目标不会执行 Sonar、打包或发布，这些目标只因条件不满足而不进入依赖链，构建整体仍然成功。显式传 `--target=Package` 或 `--target=Publish` 时，如果运行环境不满足发布条件，Cake 会报 `Could not reach target 'Package' since it was skipped due to a criteria.`（目标名相应变化）并以非零状态退出；这属于预期行为。本地检查包元数据可以设置 tag 环境变量后模拟流水线（见[验证记录](verification.md)），或直接对项目执行 `dotnet pack`。

### 按项目构建，不依赖解决方案文件

本仓库有意不提供 `.sln`。`Build` 直接调用 `dotnet build` 遍历源码项目和测试项目；`Test` 直接遍历 `_context.TestProjects`；`Package` 直接遍历 `_context.SourceProjects`。模板最初按 `.sln` 循环，在无解决方案的本仓库中会没有可执行项目并报 `No OpenCover coverage reports were produced under ./TestResults.`，因此已改为上述项目列表。

逐项目构建还有一个原因：同级 `Scorpio.Core` 目录位于本仓库之外，经解决方案构建时跨目录的 `ProjectReference` 可能仍以 `Debug` 构建；逐项目调用能正确继承 `Release`。日志中应确认 `Scorpio.Core` 输出在 `bin/Release` 下。

### 测试与覆盖率

`Test` 使用 `coverlet.runsettings`，以 XPlat Code Coverage 的 OpenCover 格式写入 `TestResults/**/coverage.opencover.xml`。配置通过 `Include` 只收集 `Scorpio.EventBus` 自有程序集的覆盖率，并排除测试工程及 CI 检出到同级目录的 `Scorpio.Core` 源码。随后 ReportGenerator 合并报告，`-assemblyfilters:+Scorpio.EventBus` 让 `.coverreports/index.html` 只展示本仓库产品代码。本地默认完成后会调用系统默认程序打开报告；自动化环境请传 `--openCoverage=false`。任一测试失败、没有覆盖率文件或 ReportGenerator 失败都会让构建失败。

### SonarCloud

Sonar 阶段只读取环境变量 `SONAR_TOKEN`，不会把令牌拼到命令行或打印。项目键为 `project-scorpio_Scorpio.EventBus`，组织为 `project-scorpio`，OpenCover 报告路径已写入 scanner 参数。`sonar.exclusions` 排除构建产物、工具目录以及 CI 为项目引用克隆到同级目录的 `Scorpio.Core`；`sonar.coverage.exclusions` 排除 `build.ps1`、`build.sh`、`build.cmd` 这些没有 .NET 覆盖率语义的 CI 脚本。PR 构建传入 `sonar.pullrequest.key`，在 GitHub Actions 上还显式传入 `sonar.pullrequest.branch` 与 `sonar.pullrequest.base`；非 PR 且分支不是 `main` 时才传入 `sonar.branch.name`，`main` 推送作为项目的主分支分析。没有令牌时流水线会回退为 Build/Test 并成功完成。真实 `main` 最新分析已成功（提交 `38200c7`，2026-12-20T13:53:16Z），SonarCloud 项目默认分支为 `main`，当前质量门禁为 `OK`；最近核对的行覆盖率为 `98.0%`、分支覆盖率 `93.8%`、总体覆盖率 `96.6%`。历史首次扫描的质量门禁问题及本次修正过程见[验证记录](verification.md)。

## 依赖模式

`Directory.Build.props` 根据是否存在同级 Core 源项目自动选择：

- **本地项目模式（默认在含 Core 的完整工作区）**：`Scorpio.EventBus` 通过 `ProjectReference` 引用 `../Scorpio.Core/src/Scorpio/Scorpio.csproj`。修改 Core 或 EventBus 源码后重新构建即可，不需要先发布包。
- **NuGet 包模式（独立 checkout / 可选验证）**：通过 `PackageReference` 还原 `Scorpio` 的固定版本（当前 `ScorpioNuGetVersion=0.1.5`）。可用 `-p:UseLocalProjectReferences=false` 强制包模式，或用 `-p:UseLocalProjectReferences=true` 强制项目模式。

两种模式打出的 `.nuspec` 都把依赖声明为带版本的 NuGet 依赖，而不是项目路径：唯一的包 `Scorpio.EventBus` 依赖 `Scorpio 0.1.5`。`Package` 沿用此前构建选定的依赖模式。`netstandard2.0` 目标还依赖 `Microsoft.Extensions.DependencyInjection.Abstractions` `3.1.31`。

包模式要求 NuGet 源中已存在对应版本。**本次验证时 nuget.org 公开的 `Scorpio` 最新为 0.1.2，0.1.5 尚未发布**；在完整本地工作区做包模式验证时，需要把同级 Core 生成的本地 feed（`.local-feed015/`，包含 `Scorpio.0.1.5.nupkg` 与 `Scorpio.Utilities.0.1.5.nupkg`）加入还原源。仓库的 `nuget.config` 只配置了 nuget.org，因此真实 GitHub Actions 构建不依赖尚未公开的 Core 包，而是由 `.github/workflows/ci.yml` 的 `Checkout Scorpio.Core v0.1.5` 步骤克隆公开的 `Scorpio.Core` `v0.1.5` tag 到同级目录，使用项目模式。以后升级 Core 时，要同步更新该 tag、workflow 和 `versions.props` 中的 `ScorpioNuGetVersion`。

## 独立版本号

`versions.props` 是唯一版本来源。`Scorpio.EventBus` 只有一组版本字段：

| 字段/产物 | 当前值或规则 |
| --- | --- |
| `ScorpioEventBusVersionPrefix` | `Major.Minor.Patch`，当前 `0.1.5` |
| `ScorpioEventBusVersionSuffix` | 当前 `preview.1` |
| tag 版本 | `0.1.5-preview.1` |
| `dev` 分支示例（build 103） | `0.1.5-preview.1-dev.103` |
| `AssemblyVersion` | `前缀.0`，当前 `0.1.5.0` |
| `FileVersion` | CI 上写入 `前缀.<build number>`；本地默认使用提交的 VersionBuild |

- 只修改版本字段；不需要改 csproj。Cake 的 `Build` 和 `Package` 把计算后的 `ScorpioEventBusVersionSuffix`、`ScorpioEventBusVersionBuild` 作为 MSBuild 属性传入。
- tag 构建保留 `VersionSuffix` 的已提交值；`dev` 分支的每日构建在已提交后缀后追加 `-dev.<GITHUB_RUN_NUMBER>`。把后缀留空可生成正式版 `0.1.5`。
- `ScorpioNuGetVersion` 是独立的外部依赖钉住值，不跟随 EventBus 包版本或每日后缀变化；本地开发版本不会流入已声明的依赖版本范围。
- `ProductVersion` 由 .NET SDK 根据最终包版本附带构建元数据。

## GitHub Actions

主流水线定义在 `.github/workflows/ci.yml`。本仓库是新独立仓库，没有 `appveyor.yml`；Cake 脚本沿用模板的环境识别分支，但当前仓库只配置 GitHub Actions。workflow 在 `push` 到 `main`、`dev` 或 `v*` tag，以及面向 `main`、`dev` 的 `pull_request` 时运行，也支持 `workflow_dispatch`。

单个 job 在 `windows-latest` 上执行：checkout 完整历史（`actions/checkout@v7`）、安装 .NET SDK `10.0.100`（`actions/setup-dotnet@v6`）、把 `Scorpio.Core` `v0.1.5` 浅克隆到仓库同级目录、运行 `./build.ps1`。workflow 只有 `contents: read` 权限，PR 的并发运行会自动取消旧运行，job 超时 45 分钟。

| 触发 | 配置/版本 | 行为 |
| --- | --- | --- |
| 本地运行 | 默认 `Debug`；指定 `--configuration=Release` 可覆盖 | Clean → Build → Test → ReportGenerator；Sonar/Package/Publish 跳过 |
| PR 到 `main` / `dev` | `Release`；不打包 | Sonar（有令牌）或回退 Build/Test → ReportGenerator；不打包、不发布 |
| `dev` 分支非 PR 推送、在 `dev` 上手动触发 | `Release`；追加 `-dev.<GITHUB_RUN_NUMBER>` | Sonar（有令牌）或回退 → Package → Publish；缺少发布密钥时 Publish 失败 |
| `v*` tag 推送 | `Release`；使用已提交后缀 | Sonar（有令牌）或回退 → Package → Publish；缺少发布密钥时 Publish 失败 |
| `main` 推送 | `Release` | Sonar（有令牌）或回退 Build/Test → ReportGenerator；不打包、不发布 |
| 其他分支 | `Release` | Sonar（有令牌）或回退 Build/Test → ReportGenerator；不打包、不发布 |

`Checkout Scorpio.Core v0.1.5` 会在同级目录缺少 Core 源项目时浅克隆 `https://github.com/project-scorpio/Scorpio.Core.git` 的 `v0.1.5` tag；克隆失败会立即让 job 失败。该步骤使 CI 走项目模式并测试与公开 Core 标签的源码兼容性，不要求先把未发布的 Core 或 EventBus 包推到公共源。

构建结束后无论成功或失败，workflow 都用 `actions/upload-artifact@v7` 尝试上传测试与覆盖率报告（`TestResults/**`、`.coverreports/**`）以及包（`artifacts/*.nupkg`、`*.snupkg`）；没有文件时忽略，保留 14 天。artifact 名称带 `run_number` 与 `run_attempt`，同一提交重跑不会覆盖旧尝试。

### 需要在 GitHub 配置的 Secrets

在仓库 `Settings → Secrets and variables → Actions` 中配置（不要提交到仓库）：

| 变量 | 必需性 | 说明 |
| --- | --- | --- |
| `NUGET_API_KEY` | 发布时必需 | NuGet 源 API Key；兼容旧名 `NugetApiKey`；`dev` 推送或 tag 缺少它时 Publish 失败 |
| `NUGET_SOURCE` | 可选 | 包推送源；兼容旧名 `NugetPushUrl`；都未设置时默认 `https://www.myget.org/F/project-scorpio/api/v2/package` |
| `NUGET_SYMBOL_SOURCE` | 可选 | 符号包推送源；兼容旧名 `SymbolsPushUrl`；未设置时沿用 `NUGET_SOURCE` |
| `SONAR_TOKEN` | 可选（未设置时跳过并回退 Build/Test） | 首次真实运行已由运行环境提供并执行真实扫描；配置可在组织或仓库层级，维护者应在仓库设置中确认来源与轮换 |

`Publish` 缺少 API Key 会直接失败，不会静默跳过。推送命令为 `dotnet nuget push <package> --source <source> --api-key <secret> --skip-duplicate`，先用普通 `.nupkg`、再用 `.snupkg`；密钥以 `AppendQuotedSecret` 掩码，不写入日志。真实外部推送本次未执行，只用临时本地目录源模拟验证了命令与参数路径（目录源不保存 `.snupkg`）。

## 发布前检查

1. 确认 `versions.props` 的 EventBus 版本字段和 `ScorpioNuGetVersion` 已更新，且对应的 `Scorpio.Core` tag 可访问（或团队另外配置了发布版 Core 的 NuGet 源）。
2. 本地运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 --openCoverage=false`，确认 43 个测试通过、0 error，并生成只含自有产品程序集的覆盖率报告。
3. 在 GitHub Actions 上确认真实 `Release` 构建、Core 克隆、测试与覆盖率；`push main` 与手动触发已通过真实运行验证。`SONAR_TOKEN` 可用时会执行 SonarCloud 分析并检查最新提交的质量门禁；本次范围修正后为 `OK`。
4. 先在 `dev` 分支验证每日包名与发布凭据，再由维护者推送 tag 触发预览包。当前预览版只生成了本地包，未上传 nuget.org、MyGet 或任何公共源；实际发布仍需维护者配置密钥并执行，并完成独立的发布评审。
