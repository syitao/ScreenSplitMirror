# 发布与依赖说明

## 1. 是否必须搭配 VDD

**当前架构必须搭配虚拟显示器驱动。** Windows 的扩展桌面需要操作系统认可的显示输出；一个普通应用窗口不能凭空成为第二块可放窗口、可点击、可由桌面复制抓取的显示器。本项目用 Virtual Display Driver（VDD）创建两块 `800×900` 的间接显示设备，再把它们合成为同一块物理屏上的左右画面。

因此发布时应采用以下方式之一：

1. **推荐：源码开源，发布包内附未经修改的官方 VDD 与安装脚本。** `install.ps1` 会校验固定版本的 SHA-256，并在管理员确认后安装已签名的驱动。
2. 只发布应用，由用户自行安装官方 VDD 并配置两块 `800×900` 扩展屏。这样分发最轻，但安装门槛更高，而且 VDD 新版本可能改变 XML 字段或设备行为。
3. 换用其他间接显示驱动，需要重新验证设备枚举、拓扑、刷新率和驱动许可，不能直接把当前安装器套过去。

VDD、SharpDX、nefcon 都采用允许再分发的 MIT 许可证。发布压缩包必须保留 `THIRD_PARTY_NOTICES.md` 及三个许可证文本，不得删除版权声明。VDD 是内核驱动，安装必须由用户明确确认管理员权限；本项目不会在后台静默提权。

## 2. 先准备可发布仓库

建议在 GitHub 建一个**独立仓库**，不要让 `dist/`、`test-output/`、本机测试截图和临时目录进入源码历史。项目已提供：

- `.gitignore`：排除构建输出、便携包、测试截图和编辑器文件；
- `release.ps1`：生成可直接上传的 Windows x64 便携发布包；
- `THIRD_PARTY_NOTICES.md` 与第三方许可证文本。

发布前还要做三件事：

1. 项目级 `LICENSE` 已采用 MIT License，并与第三方组件许可文本一并随源码包和离线安装包分发。
2. 在没有旧版本残留的 Windows 10/11 x64 机器上安装测试，再在干净虚拟机验证驱动卸载/重装。
3. 若要减少 SmartScreen“未知发布者”提示，为 `ScreenSplitMirror.exe` 和最终安装器购买并应用 Authenticode 代码签名证书。自签名证书不能消除普通用户机器上的警告。

## 3. 生成发布包

在本目录执行：

```powershell
.\build.ps1
.\release.ps1 -Version 1.0.0
```

将在 `release\` 生成：

- `ScreenSplitMirror-v1.0.0-win-x64.zip`
- `ScreenSplitMirror-v1.0.0-win-x64.zip.sha256`
- `ScreenSplitMirror-v1.0.0-source.zip`
- `ScreenSplitMirror-v1.0.0-source.zip.sha256`
- `SHA256SUMS.txt`

离线安装压缩包内包含程序、SharpDX 运行库、官方 VDD/nefcon 压缩包、配置、`install.ps1`、`install.cmd`、README、发布说明及许可证。用户完整解压后双击 `install.cmd`，并在 UAC 中确认管理员权限即可。源码压缩包与本地 Git 仓库内容对应，可直接作为 GitHub 或 Gitee Release 附件发布。

## 4. 发布到 GitHub 或 Gitee

本地项目已经是独立的 `main` 分支 Git 仓库，并创建了首个提交和附注标签 `v1.0.0`。发布前可检查：

```powershell
git status --short --branch
git log -1 --oneline --decorate
```

### 方式 A：GitHub CLI（推荐）

先登录一次，凭据由 `gh` 保管，不要写进仓库：

```powershell
gh auth login
```

登录后在项目目录创建远端仓库并推送当前分支：

```powershell
gh repo create <你的GitHub账号>/ScreenSplitMirror --public --source . --remote origin --push
git push origin v1.0.0
```

创建 GitHub Release，把离线包、源码包与校验文件作为 Release Assets 上传：

```powershell
gh release create v1.0.0 `
  .\release\ScreenSplitMirror-v1.0.0-win-x64.zip `
  .\release\ScreenSplitMirror-v1.0.0-win-x64.zip.sha256 `
  .\release\ScreenSplitMirror-v1.0.0-source.zip `
  .\release\ScreenSplitMirror-v1.0.0-source.zip.sha256 `
  .\release\SHA256SUMS.txt `
  --title "分屏助手 ScreenSplitMirror v1.0.0" `
  --notes-file .\RELEASE_NOTES.md
```

### 方式 B：网页操作

1. GitHub 右上角 **New repository**，选择 Public，不要勾选自动生成 README（本地已有）。
2. 按网页提示 `git remote add origin ...`、`git push -u origin main`。
3. 仓库右侧 **Releases → Draft a new release**，选择标签 `v1.0.0`。
4. 填写标题和更新说明，把 `release\` 下的 ZIP 与 `.sha256` 拖入附件区域后发布。

GitHub 官方说明 Releases 用来发布带二进制附件和发行说明的软件版本：[管理存储库中的发行版](https://docs.github.com/zh/repositories/releasing-projects-on-github/managing-releases-in-a-repository)。

### 方式 C：Gitee

1. 在 Gitee 新建空的公开仓库 `ScreenSplitMirror`，不要勾选使用 README 初始化。
2. 把地址换成实际账号地址并推送 `main` 与标签：

```powershell
git remote add origin https://gitee.com/<你的Gitee账号>/ScreenSplitMirror.git
git push -u origin main
git push origin v1.0.0
```

3. 在仓库的 **发行版 → 新建发行版** 中选择标签 `v1.0.0`，标题填写“分屏助手 ScreenSplitMirror v1.0.0”，正文使用 `RELEASE_NOTES.md`。
4. 上传 `release\` 下的离线包、源码包、各自 `.sha256` 和 `SHA256SUMS.txt`，然后发布。

后续每个版本递增 `Version`、重新构建、提交源码、创建新标签并上传新的 ZIP 和哈希。源码标签与二进制标签必须对应同一个提交。

## 5. 发布到魔搭社区（ModelScope）

魔搭社区的主业是模型、数据集和在线 AI 创空间；它不是 Windows 桌面安装包的软件商店。官方“创空间”支持的是 Gradio、Streamlit 和 Static 网页，不适合直接运行这个 Win32/Direct3D 程序。参见 [创空间介绍](https://modelscope.cn/docs/studios/intro)。

可以把 ModelScope 当作**国内项目展示与下载镜像**：

1. 在 ModelScope 注册并创建访问令牌。
2. 创建一个公开的模型/工具仓库，例如 `你的账号/ScreenSplitMirror`，把它定位为“Windows 双桌面工具与发行文件”，不要伪装成 AI 权重模型。
3. 安装官方客户端并上传一个整理好的发布目录：

```powershell
pip install -U modelscope
modelscope upload 你的账号/ScreenSplitMirror .\publish-modelscope `
  --repo-type model `
  --token $env:MODELSCOPE_TOKEN
```

`publish-modelscope\` 建议包含 `README.md`、截图、`ScreenSplitMirror-v1.0.0-win-x64.zip`、`.sha256`、源码压缩包和许可证。不要把 Access Token 写进 README、脚本或提交历史。ModelScope 官方上传文档列出了 CLI、Python SDK 与 Git 三种方式以及单文件/总文件限制：[模型的上传](https://modelscope.cn/docs/models/upload)。

也可创建一个 Static 创空间作为中文落地页，展示界面截图、系统要求、GitHub Release 下载链接和校验码；但真正的 `.exe/.zip` 仍作为仓库附件或由其他可信下载源提供。国内用户下载 GitHub 较慢时，可在同一版本发布后同步镜像 ZIP，并确保两个位置的 SHA-256 完全一致。

## 6. 面向用户的说明模板

README/Release Notes 应明确写出：

- 支持 Windows 10/11 x64；当前固定排布为物理屏 `1600×900`，VDD 输出两个 `800×900 @ 60Hz`。
- 首次安装 VDD 需要管理员权限和一次重启/重新枚举显示设备的准备；应用本身为普通用户权限。
- 应用无联网、无遥测；会读取桌面快捷方式、移动由任务栏启动的普通应用窗口，并临时把鼠标限制在虚拟桌面区域。
- 停止/退出会恢复窗口与鼠标；崩溃断电后可在再次启动时重新接管仍留在虚拟屏上的窗口。
- 向日葵等第三方远程软件自身更新窗口类名后，可能需要适配；UAC 安全桌面、锁屏与部分独占全屏游戏不属于普通桌面捕获范围。
- 提供卸载步骤：先退出应用并删除快捷方式，再在设备管理器卸载 Virtual Display Driver；可选 `-AutoStart` 的启动项说明。

## 7. 持续集成的可选升级

当前 `build.ps1` 只依赖 Windows 自带 `.NET Framework 4.x csc.exe`，可以在 GitHub Actions 的 `windows-latest` runner 上构建，再使用官方 `softprops/action-gh-release` 或 `gh release create` 上传产物。发布前至少自动检查：

```powershell
.\build.ps1
.\release.ps1 -Version $env:GITHUB_REF_NAME
```

驱动安装、真实多显示器拓扑、AweSun 远程会话和桌面输入无法由普通 CI 充分验证，必须保留一台 Windows 物理机或交互式虚拟机做发布前人工回归。
