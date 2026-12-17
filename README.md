# MyWorkTodos

一个 Windows 原生的待办事项应用，使用 **WinUI 3** 开发，支持富文本与图片内容，并内置可开关的**本机 MCP 服务**，让 Codex、Antigravity、Grok Build 等 AI 应用可以直接读写你的待办。

![界面截图](docs/screenshot.png)

## 功能

- **待办管理**：新建、编辑、完成、删除（删除需二次确认，确认后物理删除）。
- **富文本内容**：正文支持加粗、斜体、下划线、删除线、项目符号、编号列表，以及插入图片。
- **筛选**：全部 / 未完成 / 已完成，默认显示未完成。
- **优先级与截止日期**：高 / 普通 / 低三档，卡片上显示优先级标签与截止日期（逾期标红）。
- **响应式卡片布局**：按窗口宽度自动分列，窗口越宽列数越多。
- **事项 ID**：每个事项使用 [ULID](https://github.com/ulid/spec) 作为唯一 ID，卡片上可一键复制。
- **SQLite 存储**：数据保存在本地 SQLite 数据库中。
- **系统托盘**：关闭窗口后驻留托盘继续运行；托盘左键显示窗口，右键菜单可显示或退出；程序只允许运行一个实例。
- **MCP 服务**：右上角开关控制，每次启动默认关闭；开启时弹出连接信息（地址、给 AI 应用的提示词、JSON 配置），均可一键复制。
- **视觉**：主题色 `#4647AE`，Mica 背景，白色卡片。

## 无限画布

在顶部切换到「无限画布」，新建画布或按名称、描述搜索。点击卡片打开编辑器。每张画布独立保存内容、位置和缩放比例。

| 操作 | 方法 |
| --- | --- |
| 添加便签 | 双击空白处，或按 N 后点击放置 |
| 添加文字、矩形 | 按 T、R 后点击放置 |
| 连线 | 按 L，依次点击起点和终点元素 |
| 平移、缩放 | 中键拖动或空格加左键拖动，滚轮以指针为中心缩放 |
| 查看全部 | 按 F，或点击右下角的适应窗口按钮 |
| 选择、移动 | 按 V，单击选择或拖动框选，Shift 加单击增减选中项，拖动选中元素移动 |
| 调整大小 | 单选元素，拖动右下角手柄 |
| 对齐 | 多选后使用顶部工具栏，按选区外框左对齐、右对齐、顶部对齐、底部对齐或居中 |
| 调整间距 | 点击「间距」，输入水平或垂直边距。选中至少三个元素时可均匀分布。连线自动跟随 |
| 编辑文字和颜色 | 双击元素，或选中后按 F2 |
| 复制、粘贴 | 在当前画布内按 Ctrl+C、Ctrl+V，同时复制两端元素会保留连线 |
| 删除 | 选中后按 Delete，删除元素时同时移除相连的箭头 |
| 撤销、重做 | Ctrl+Z、Ctrl+Y，保留本次打开期间最近 80 步编辑 |
| 保存 | 自动保存，Ctrl+S 立即保存。保存失败时请点击重试 |

## 运行环境

- Windows 10 1809（10.0.17763）及以上，x64。
- 使用安装包或打包产物运行时，**不需要**另外安装 .NET 或 Windows App SDK。

## 数据位置

| 内容 | 位置 |
| --- | --- |
| 待办和画布数据库 | `%AppData%\MyWorkTodos\todos.db` |

- 卸载程序不会删除数据；换电脑时拷贝 `todos.db` 即可迁移。
- 可通过环境变量 `MYWORKTODOS_DATA_DIR` 指定其他数据目录（调试、测试时很有用）。

## MCP 服务

在应用右上角打开 **MCP** 开关后，会在本机启动一个 MCP 服务：

- 地址：`http://127.0.0.1:38765/mcp`
- 协议：Streamable HTTP（JSON-RPC 2.0，POST）
- 认证：无

### 安全说明

服务**只允许本机访问**，不需要授权：

- 仅监听回环地址 `127.0.0.1` / `localhost`，局域网其他设备无法连接。
- 每个请求都会校验：来源地址必须是回环地址、`Host` 头必须是本机、若带有 `Origin` 头也必须是本机（用于防止网页跨站调用）。
- 删除类操作需要显式传入 `confirm=true`。

### 客户端配置

开启开关后，应用会弹出现成的配置。通用 JSON 格式如下：

```json
{
  "mcpServers": {
    "my-work-todos": {
      "url": "http://127.0.0.1:38765/mcp"
    }
  }
}
```

弹窗里还提供了一段提示词，可以直接发给 Codex、Antigravity、Grok Build 等应用，让它们自行完成添加。

### 提供的工具

| 工具 | 说明 |
| --- | --- |
| `list_todos` | 列出待办，支持按状态、关键字筛选，可限制数量 |
| `get_todo` | 按 ID 获取单个待办的完整内容；默认以 MCP `image` 内容块返回内嵌图片（可通过 `include_images` 控制） |
| `create_todo` | 新建待办（标题、内容、优先级 `low`/`normal`/`high`、截止日期 `yyyy-MM-dd`） |
| `update_todo` | 修改待办；`due_date` 传空字符串表示清除截止日期 |
| `set_todo_done` | 标记完成或未完成 |
| `delete_todo` | 删除待办，必须传 `confirm=true` |

> 通过 MCP 写入的正文为纯文本，会被转换为富文本保存。

## 从源码构建

需要 [.NET SDK 11.0](https://dotnet.microsoft.com/download) 或更高版本。

```powershell
# 调试运行
dotnet run

# 或只编译
dotnet build
```

## 打包

双击项目根目录的 **`pack.bat`** 即可，脚本会依次：检查环境 → 发布（Release、win-x64、自包含）→ 生成压缩包 → 生成安装包。

输出在 `dist\` 目录：

| 文件 | 说明 |
| --- | --- |
| `MyWorkTodos\` | 程序文件夹，双击其中的 `MyWorkTodos.exe` 运行（需保留整个文件夹） |
| `MyWorkTodos-win-x64.zip` | 免安装压缩包 |
| `MyWorkTodos-Setup-<版本>.exe` | 安装包（简体中文界面，默认安装到当前用户目录，无需管理员权限） |

生成安装包时，脚本优先使用 `%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe`，其次查找系统安装的 Inno Setup 7。找不到时，依次查找 `PATH` 中的 `ISCC.exe` 和 Inno Setup 6 的默认安装目录。仍未找到时，脚本会尝试通过 `winget` 自动安装。打包日志会显示实际使用的编译器路径。

安装包配置见 `installer\setup.iss`。打包脚本自动读取 `MyWorkTodos.csproj` 的 `<Version>`（当前为 0.0.1，未经允许不要升级）。

## 项目结构

```text
App.xaml(.cs)            应用入口、单实例、托盘与窗口生命周期
Views\
  Canvas\                画布列表、编辑器、指针交互与绘制
  MainWindow.xaml(.cs)   主窗口（自绘标题栏、Mica 背景）
  MainPage.xaml(.cs)     主界面、筛选、卡片列表与 MCP 开关
  Converters.cs          界面绑定用的转换函数
  Dialogs\
    TodoDetailDialog.cs  待办详情
    TodoEditorDialog.cs  新建与编辑待办（富文本编辑器）
Models\
  CanvasDocument.cs      画布名称、描述和更新时间
  CanvasElement.cs       画布元素和视口
  TodoItem.cs            待办数据模型
  TodoGroup.cs           待办列表分组
Data\
  AppDatabase.cs         公共 SQLite 连接
  CanvasRepository.cs    画布管理与内容持久化
  TodoRepository.cs      SQLite 数据访问
Services\
  McpServer.cs           本机 MCP 服务
  TrayIcon.cs            系统托盘（Win32 实现）
  RtfImages.cs           从 RTF 中提取图片与缩略图
Assets\                  应用图标（app-icon.png、app.ico）
installer\               安装包脚本（Inno Setup）
tools\make-icon.ps1      重新生成应用图标
pack.bat / pack.ps1      一键打包脚本
```

## 技术栈

- WinUI 3（Windows App SDK 2.x，非打包 / unpackaged）
- .NET 11
- Microsoft.Data.Sqlite 11
- 内置 `HttpListener` 实现的 MCP 服务
