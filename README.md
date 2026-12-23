# KartRiderChallengerTool

面向本地离线单机环境的挑战者模式 `.lpk` / `.ksv` 配置编辑与进度管理工具（Windows `.NET Framework 4.8` 单文件 GUI）。

> **声明**：本项目仅用于个人本地离线学习与数据格式研究，不包含任何游戏本体、素材或联机服务，**严禁用于官方联网客户端**。

## 功能概览

- **单文件绿色运行**：基于 Windows 10/11 自带 `.NET Framework 4.8` 编译，约 191 KB，零外部依赖，不写注册表。
- **动态资源解析**：自动检索本地目录中的数据分包、赛道词典与道具名称表，不写死分包路径，跨机器通用。
- **三步自定义换图**：自动索引本机计时 `.ksv` 录像，按「选关卡 → 选主题 → 选赛道」写入挑战者关卡；默认同步对手昵称、车辆、角色、服装、喷漆、染色剂与圈数，支持已选标记、重复选图提醒与无损调序。
- **精细编辑与方案分享**：支持 1~40 关列表管理、三小关（对决 / 追击 / 逃脱）中文名称搜索编辑、单关及全量还原，以及单文件 `.zip` 方案导入导出。
- **地图对照表**：内置本地客户端赛道中文名、主题、赛道 ID 与 `.ksv` 文件名查询，支持筛选与导出 CSV。
- **本地闯关进度插件**：内嵌 `Launcher_V2` 进度插件（`ChallengerProgressMod.dll`），支持一键启停、逐关通关解锁、真实 1~3 星显示、自定义解锁规则与本地进度存档。
- **安全重打包**：首次写入前自动备份原版文件至 `Backup\`，未修改条目逐字节复用，写入后自动校验并同步校验清单。

## 使用方式

1. 准备已配置好 [yanygm/Launcher_V2](https://github.com/yanygm/Launcher_V2) 的独立本地离线目录（切勿在官方联网客户端目录使用）。
2. 从 [Releases](../../releases) 下载单文件 `KartRiderChallengerTool.exe`，放入该目录或其子目录双击运行。
3. 修改完成后，在客户端关闭状态下点击 **「应用并打包」** 即可。

## 源码编译

环境要求：Windows 10/11（64 位）+ 任意版本 .NET SDK（仅调用内置 Roslyn 编译器，无需联网还原依赖）。

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

输出产物：`dist\KartRiderChallengerTool.exe`。

## 目录结构

```text
KartRiderChallengerTool/
├── Core/                     # LPK v4 读写、KSV 解析、词典加载、打包引擎、方案与进度管理
├── Mod/ChallengerProgressMod/# Launcher_V2 本地闯关进度插件源码（编译时内嵌主程序）
├── UI/                       # WinForms 界面与各功能弹窗
├── Program.cs
├── KartRiderChallengerTool.csproj
├── app.manifest
└── build.ps1
```

## 致谢

- [yanygm/Launcher_V2](https://github.com/yanygm/Launcher_V2)（AFL-3.0）：本项目中的 LPK v4 读写、加密块解码及部分数据结构参考自该项目。

## 免责声明与协议

- 本仓库仅包含纯工具源代码，不含任何第三方游戏客户端、资源文件、启动器本体或受版权保护的内容。
- 使用者须自行承担使用风险，并确保仅在合规的本地离线环境中使用。
- 本项目基于 [MIT License](LICENSE) 开源发布。
