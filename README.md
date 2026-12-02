# TransBook

TransBook 是一个面向 Windows 的轻量翻译与生词记录工具。目标是使用全局热键快速查词，并将单词和短语保存到本地 JSONL 生词本。

> 当前已完成 M1：支持托盘静默运行、单实例、Ctrl+Q 全局唤起/隐藏、Esc/失焦隐藏和托盘退出。翻译及生词保存功能将在后续里程碑实现。

## 开发环境

- Windows 10/11 x64
- .NET 8 SDK
- Git

## 构建与测试

```bash
dotnet restore TransBook.sln
dotnet build TransBook.sln -c Release
dotnet test TransBook.sln -c Release
```

运行应用：

```bash
dotnet run --project src/TransBook/TransBook.csproj
```

## 当前使用方式

启动后默认不显示主窗口，只在系统托盘显示图标。

- `Ctrl+Q`：唤起或隐藏主窗口。
- `Esc`：隐藏主窗口。
- 窗口失焦：自动隐藏。
- 托盘右键：打开、设置或退出；设置页将在 M4 实现。
- 双击托盘图标：打开主窗口。

如果 `Ctrl+Q` 被其他程序占用，应用会显示警告，仍可操作托盘；可配置热键将在 M4 实现。

## 仓库结构

```text
src/TransBook/          WPF 应用
tests/TransBook.Tests/  xUnit 测试
config.example.json    本地配置示例，不包含真实凭据
```

真实 AppID、AppKey、用户词库和本地配置不得提交到 Git。

## 开发路线

- M0：环境、解决方案与 Git 基线
- M1：托盘、单实例和全局热键
- M2：选区抓取与百度翻译
- M3：本地词库和分类
- M4：设置、CSV 导出和完整测试
- M5：完整文档、发布和 v0.1.0
