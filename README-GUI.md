# BBDown GUI

这是给 BBDown 增加的 Windows 图形界面外壳。GUI 不重写下载核心，而是调用同目录下的 `BBDown.exe`，负责生成命令、展示日志、打开登录窗口并管理输出目录。

## 直接运行

已发布版本在：

```text
dist\BBDown-GUI\BBDown.Gui.exe
```

双击 `BBDown.Gui.exe` 后：

1. 在“链接/BV”输入视频链接或 BV 号。
2. 选择保存目录。
3. 默认开启“手动选择流”“多线程下载”以及字幕/封面下载，可按需勾选。
4. 点击“开始下载”，进度条与速度会实时显示。
5. BBDown 解析出视频流和音频流后，GUI 会弹出选择窗口，选中后点“确定”即可继续。

WEB 登录和 TV 登录会打开一个命令行窗口，用 B 站 APP 扫码即可。

## 本次源码优化

- `BBDown\BBDownDownloadUtil.cs`：
  - **分片大小随并发数自适应**（`clamp(文件大小/线程数, 1MB, 20MB)`）。此前固定 20MB/片，导致实际并发被分片数卡住（=文件大小÷20MB），选 8/16/32 线程对中小视频几乎无效；现在所选线程数能真正生效。
  - **分片重试加入指数退避并提高重试次数**（3 次立即重试 → 最多 8 次、退避至多 5s）。此前偶发的 CDN 限流/断流会让单个分片很快耗尽重试，从而整个多线程任务报废并回退单线程重下；现在能自愈，大幅减少误回退。
- `BBDown\Program.Methods.cs`：当多线程分片下载失败时，会自动清理分片并降级为单线程重试（保留作为安全网）。
- `BBDown.Gui`：WPF 图形界面项目（B 站品牌粉主题，圆角卡片 / 渐变顶栏 / 进度条），默认从同目录优先查找 `BBDown.exe`。运行需要 .NET 9 桌面运行时（`Microsoft.WindowsDesktop.App` 9.x）。

## 重新编译

本机没有全局 .NET SDK 时，可以使用仓库里的本地 SDK：

```powershell
.\.dotnet\dotnet.exe build .\BBDown.sln -c Release
```

重新发布单文件包（GUI + BBDown 均为自包含、压缩单文件，输出到 `dist\BBDown-GUI\`）：

```powershell
$dist = ".\dist\BBDown-GUI"
.\.dotnet\dotnet.exe publish .\BBDown\BBDown.csproj -c Release -r win-x64 --self-contained true -o $dist `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishAot=false
.\.dotnet\dotnet.exe publish .\BBDown.Gui\BBDown.Gui.csproj -c Release -r win-x64 --self-contained true -o $dist `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishAot=false
```

发布后把 `dist\BBDown-GUI\` 里的 `BBDown.Gui.exe` 与 `BBDown.exe` 放在同一目录分发即可；自包含单文件免装 .NET 运行时，首次启动会自解压、略慢一两秒属正常现象。
