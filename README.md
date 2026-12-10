# TransBook

TransBook 是一个 Windows 轻量翻译与生词本工具：选中英文文本，按全局热键查看中文翻译，并将单词或短语一键保存到本地生词本。

## 功能

- 托盘静默运行，不显示任务栏窗口，不进行后台轮询或静默联网。
- 主窗口无边框，标题栏拖动，支持系统原生四边/四角缩放。
- 默认 `Ctrl+Q` 唤起/隐藏，支持修改全局热键。
- 自动尝试抓取选中文本；失败时回退到原剪贴板文本或手动输入。
- 使用百度大模型文本翻译 API（API Key 鉴权），未配置 Key 或鉴权失败时回退到通用文本翻译（AppID + AppKey 签名）。
- 可切换翻译引擎：百度、PackyAPI（GPT 系）、DeepSeek（deepseek-flash）；设置页可选择引擎、Endpoint 和模型，并拉取模型列表。
- 大模型引擎下，单词会生成词典式结构化释义（核心义、分性义项、例句、用法提示）；失败自动回退百度。
- 单词查询自动接入免费词典（dictionaryapi.dev）：音标、发音、按词性分组的英文释义与例句，并通过一次批量翻译给出对应中文，帮助理解真实含义。
- 内置离线英汉词典：约 5.8 万常用词条（ECDICT，MIT 许可），断网或在线失败时自动兜底；也可设为单词优先离线查询，零延迟、不消耗额度。
- 释义可在保存前手动修改；短语和句子直接显示大模型译文。
- 生词本窗口：搜索、按分类筛选、四种排序（最近/字母/次数/最早）、修改单词/释义/分类、删除词条并支持撤销。
- 单词和短语可保存，句子只翻译、不保存；短语上限放宽到 8 个词。
- 生词分类默认“通用词组”，内置“代码开发”，支持新增和删除分类。
- 同一单词在相同分类下自动去重，并记录命中次数和最后收录时间。
- 本地 JSONL 数据、原子写入、`.bak` 备份；CSV 导出查看，JSON 备份可跨机导入（合并模式）。
- 本地翻译缓存（按引擎、Endpoint、模型和文本区分，最多 500 条），重复查询直接返回；写盘做了延迟合并。
- 独立应用图标：蓝底翻开的书页，左页 `A`、右页 `译`，包含 16–256px 多尺寸。
- 支持开机自启、单实例（再次启动会唤醒已有窗口）、失焦自动隐藏、主窗口位置和尺寸记忆。
- 配置里的 API 凭据使用 Windows DPAPI 加密后落盘，磁盘上不出现明文密钥。
- 未处理异常写入 `%APPDATA%\TransBook\logs`，应用不会静默消失。
- 在传统终端窗口（conhost、Git Bash、IDE 内置终端）里跳过自动取词，避免注入 Ctrl+C 打断正在运行的命令。
- 仅支持英文内容；选中中文、日文等文本会明确提示，不会发出无意义请求。
- 设置页提供“测试连接”，保存前就能确认凭据可用。

当前版本不包含复习算法、云同步、账号和便携模式。

## 环境要求

- 使用：Windows 10/11 x64；发布版无需另装 .NET。
- 开发：.NET 8 SDK、Git。
- 翻译：百度翻译开放平台的 AppID 和 AppKey，二者缺一不可。

## 快速开始

1. 从 `artifacts/publish/win-x64/TransBook.exe` 启动发布版。
2. 托盘图标右键选择“设置”。
3. 填写百度 AppID 和 AppKey，按需修改热键，点击“保存并关闭”。
4. 在任意应用中选中英文文本，按 `Ctrl+Q`。
5. 查看译文；单词/短语可选择分类并点击“保存生词”。

热键唤起时会短暂模拟 `Ctrl+C`，并在查询前尽力恢复原剪贴板。没有选中文本时不会用旧剪贴板覆盖上一次的查询结果，只把窗口唤回。若未抓取到文本，也可直接输入并回车。

## 翻译引擎配置

设置页“翻译引擎”可选：

| 引擎 | 说明 |
|---|---|
| 百度翻译 | 免费额度优先，按字符计费；需要 AppID、AppKey、API Key |
| PackyAPI | Responses API，可选主站、全球、优化三个 Endpoint；模型如 `gpt-6.1-terra` |
| DeepSeek | Chat Completions API，模型如 `deepseek-flash`、`deepseek-v4-pro` |

PackyAPI 与 DeepSeek 填 Key 后点击“获取模型”拉取可用列表，也可直接输入模型名。当前引擎失败时会自动回退百度。

## 百度翻译配置

1. 登录百度翻译开放平台并完成个人认证。
2. 在开发者信息页面记录 **AppID** 和 **密钥（AppKey）**。
3. 在“管理控制台 → API Key 管理”创建 **API Key**，并确保已开通“大模型文本翻译”服务。
4. 在 TransBook 设置页填写 AppID、AppKey 和 API Key。API Key 用于大模型翻译；留空时只走通用翻译。

凭据仅保存在当前用户本地配置中，并用 DPAPI 加密后落盘，不会写入日志或 Git。

## 快捷操作

| 操作 | 说明 |
|---|---|
| `Ctrl+Q` | 有选中文本时抓取并翻译；没有选中时只唤起窗口并保留上次内容；默认值，可在设置中修改 |
| 输入框回车 | 翻译输入内容 |
| 结果区“⇄ 换源重译” | 用其他翻译源重译当前内容，可顺手设为默认来源 |
| 保存按钮回车 | 翻译成功且焦点在保存按钮时，保存当前单词/短语 |
| `Esc` | 隐藏主窗口 |
| 双击托盘图标 | 打开主窗口，不自动抓取选区 |
| 🔊 读音 | 优先播放词典音频；没有音频时使用 Windows 系统语音朗读 |
| `Ctrl+Enter` | 翻译成功后快速保存 |
| 主窗口“生词本 · N” | 查看搜索、修改或删除已保存词条；N 为当前词条总数 |
| 主窗口词条旁“已收录” | 提示当前单词已存在于哪些分类 |
| 托盘“强制刷新缓存” | 把 `cache.json` 备份为 `cache_bak_yyyyMMddHHmmss.json`，并重建空缓存 |
| 托盘“退出” | 结束后台进程并释放热键和托盘图标 |

保存成功后显示“已保存 ✓”，窗口保持打开，可按 `Esc` 隐藏；重复保存同词同分类会**用最新释义覆盖旧释义**并增加命中次数，显示“已更新为最新释义 ✓”。

## 换源重译

查询成功后，结果区顶部会显示当前来源，点“⇄ 换源重译”即可用另一种引擎重译同一段内容：

- 可选内置离线词典 / 百度 / PackyAPI / DeepSeek；当前来源打勾，未配置的引擎置灰。
- 只影响这一次查询，不改全局设置；菜单底部提供“把当前来源设为默认”。
- 离线词典未收录时直接提示，不会清空已经显示的结果。

## 离线词典

程序内嵌约 5.8 万个常用英文词条，无需联网也不需要额外文件：

- 默认策略：先在线，失败才用离线（状态栏提示“已使用内置离线词典”）。
- 设置页“单词优先使用离线词典”开启后，单词查询直接本地命中；离线未收录的词仍会走在线引擎。
- 离线词典只覆盖单词（不含短语和句子），提供音标和按词性分组的中文释义，没有例句。
- 词条来源为 [ECDICT](https://github.com/skywind3000/ECDICT)，许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

重新生成词典数据（需要先下载 ECDICT 的 `ecdict.csv`）：

```bash
python tools/build-dict.py ecdict.csv src/TransBook/Resources/ecdict.bin
```

## 数据位置与备份

默认目录：`%APPDATA%\TransBook\`

| 文件 | 用途 |
|---|---|
| `config.json` | 热键、API 凭据（DPAPI 加密）、自启动、分类偏好和窗口位置 |
| `vocab.jsonl` | 生词本，一行一个 JSON 词条 |
| `categories.json` | 分类数组 |
| `cache.json` | 翻译缓存，可删除以强制刷新 |
| `audio/` | 发音音频缓存（最多 300 个文件），可随时删除 |
| `logs/` | 运行日志，按天分文件，保留 7 天，单文件超过 1MB 滚动 |
| `*.bak` | 上一次成功写入前的备份 |
| `vocab.jsonl.corrupt-*.bak` | 词库有损坏行时自动生成的整份备份 |

`vocab.jsonl` 示例：

```json
{"word":"significant","meaning":"显著的；重要的","category":"通用词组","created":"2026-12-02T12:00:00+00:00","last_seen":"2026-12-02T12:00:00+00:00","hits":1,"type":"word"}
```

- 备份时先退出 TransBook，再复制整个数据目录，或在设置页导出 JSON 备份。
- `.bak` 可在主文件损坏时手工恢复；恢复前保留损坏文件以便排查。
- CSV 通过设置页导出，带 UTF-8 BOM，可直接用 Excel 打开；CSV 不是完整恢复来源。
- JSON 备份通过设置页导入，合并模式：同词同分类取较新的释义和较大的命中次数，不删除已有词条。
- 词库存在损坏行时会跳过坏行并自动备份原文件，之后仍可正常保存；只有备份也失败才禁用保存。

## 剪贴板与权限限制

- TransBook 在显示主窗口前完成抓取，尽量不抢目标应用焦点。
- 普通文本剪贴板会尽力恢复；图片、文件、延迟渲染或应用私有格式无法保证 100% 无损。
- 如果无法可靠保存原剪贴板，工具会避免模拟复制，改用原剪贴板文本或手动输入。
- 在 conhost、Git Bash（mintty）、IDE 内置终端等窗口里，Ctrl+C 是中断命令，工具会跳过自动取词并提示手动复制；Windows Terminal 不受影响。
- 目标程序以管理员权限运行时，普通权限的 TransBook 可能无法模拟按键，可手动复制后查询。
- 不建议长期使用与常用软件冲突的热键。

## 构建与测试

在仓库根目录执行：

```bash
dotnet restore TransBook.sln
dotnet build TransBook.sln -c Release
dotnet test TransBook.sln -c Release --no-build
```

CI（GitHub Actions）在每次 push 和 PR 时执行同样的步骤，并以 `-warnaserror` 构建。

发布后可以用自检参数确认内置词典可用（结果写入日志，不弹窗）：

```bash
TransBook.exe --check-dict
# 日志应出现：自检：离线词典 57800 条；significant=重要的, 有效的, ...

TransBook.exe --check-ui
# 日志应出现：主窗口 / 设置窗口 / 生词本窗口 XAML 加载成功

TransBook.exe --check-audio hello
# 真实下载并播放一次发音，日志会写 RemoteAudio / SystemSpeech / Failed

TransBook.exe --check-shot D:\tmp\shots
# 把三个窗口离屏渲染成 PNG，用来确认改样式后布局没被改坏
```

运行开发版：

```bash
dotnet run --project src/TransBook/TransBook.csproj
```

发布自包含单文件：

```bash
dotnet publish src/TransBook/TransBook.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o artifacts/publish/win-x64
```

自包含发布体积较大，这是免安装 .NET 运行时的取舍；不启用裁剪，避免 WPF/XAML 反射问题。

## 故障排查

| 问题 | 处理 |
|---|---|
| 按热键无响应 | 检查托盘是否运行、热键是否被占用；从托盘打开设置修改热键 |
| 点「读音」没声音 | 在线音频下载失败时会自动改用系统朗读，状态栏会说明；完全没声音说明系统语音组件缺失，可运行 `TransBook.exe --check-audio hello` 看日志 |
| 点「导出」没反应 | 导出成功/失败都会弹窗（含文件路径，可直接打开所在文件夹）；取消对话框不会有提示，属正常 |
| 提示未配置凭据 | 同时填写百度 AppID 和 AppKey |
| 提示凭据或签名无效 | 核对控制台凭据，不要填入空格或其他平台 Key |
| 提示「大模型翻译不可用，已回退百度翻译」 | 模型名或 Key 分组不可用，在设置页「获取模型」重新选择，或检查账户额度 |
| 请求超时/网络失败 | 检查网络后手动重试；工具不会自动重试 |
| 未抓取选中文本 | 手动复制后唤起，或直接输入；检查目标程序权限 |
| 无法保存生词 | 检查提示、文件占用；词库有损坏行时会提示已生成 `.corrupt-*.bak` 备份 |
| 配置损坏无法启动 | 自动备份为 `config.json.corrupt-*.bak` 并用默认配置启动，重新填一次凭据即可 |
| 第二次启动没有新窗口 | 工具是单实例，会唤醒已有窗口；热键和配置都在托盘菜单里 |

## 项目结构

```text
src/TransBook/
  Models/       配置、词条和翻译结果
  Services/     翻译、取词、配置（DPAPI 加密）、词库、分类、缓存、CSV/JSON 和原子写入
  Platform/     热键、托盘、单实例和自启动
  Resources/    图标与内置离线词典（ecdict.bin）
tools/          构建期脚本（词典编译）
  App.xaml.cs   应用生命周期和组合根
tests/TransBook.Tests/  xUnit 测试（83 个用例）
.github/workflows/      CI：Release 构建 + 测试
docs/design.md          设计与实现说明
docs/user-guide.md      详细使用手册
```

## 开发与 Git 约定

- `main` 保存稳定里程碑，每个里程碑形成独立提交，发布使用 annotated tag。
- 运行时不使用第三方依赖，测试依赖仅进入测试项目。
- 不提交 `config.json`、真实凭据、`vocab.jsonl`、`categories.json`、`.bak` 或发布产物。
- 修改持久化逻辑时必须补充对应测试，保持 Release 构建零警告。
- 详细设计见 [docs/design.md](docs/design.md)，操作说明见 [docs/user-guide.md](docs/user-guide.md)。

## 隐私说明

翻译文本会发送到当前选择的翻译引擎（百度 / PackyAPI / DeepSeek）；单词查询还会把单词本身发送到免费词典 dictionaryapi.dev 以获取参考释义。生词本和配置保存在本机；应用不包含遥测、更新检查或广告。

`config.json` 里的 API Key 和 AppKey 使用 Windows DPAPI 以当前用户为范围加密，磁盘上只保存 `dpapi:` 开头的密文。密文与当前 Windows 用户绑定，换用户或换机后需要重新填写凭据；如果整个数据目录被复制到另一台机器，加密字段会失效并需要重填，其他配置和词库不受影响。
