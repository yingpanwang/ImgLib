# ImgLib

> 一款桌面水印工具，支持图片水印添加、批量导出和实时预览。

基于 **.NET 8 + Avalonia UI + SkiaSharp** 构建，支持 JPEG / PNG / GIF 浏览与预览，并已验证 Nikon NEF RAW 的元数据读取，提供丰富的视觉效果（虚化背景、圆角、阴影、多行文字与文字平铺水印）和可控的批量导出能力。

---

## 功能特性

### 图片管理
- 支持 **JPEG、PNG、GIF** 浏览与预览
- RAW：已验证 **Nikon NEF**（含专属 EXIF 字段解析）
- 缩略图列表浏览，支持**分页加载**和**无限滚动**

### 水印效果
- **虚化背景**（Gaussian Blur），可调节模糊强度（预设 + 自定义）
- **圆角裁剪**，可调节圆角半径（预设 + 自定义）
- **图片阴影**，支持 X/Y 偏移和模糊强度（预设 + 自定义）
- **多行文字水印**，支持换行符分割
- **文字平铺水印**：全图平铺模式，支持间距、密度与旋转角度调节；对非正、非有限、溢出和超密参数做边界校验，并在渲染过程中响应取消
- 水印文字**自适应缩放**（根据图片尺寸自动调整字体大小）
- 水印文字阴影（偏移 + 模糊，预设 + 自定义）
- **水印样式预设**：可将当前水印样式保存为 JSON 预设，并在预设列表中加载或删除

### EXIF 模板
- 读取完整 EXIF 元数据（相机型号、光圈、快门、ISO、焦距等）
- 支持 **Nikon 专属 EXIF 字段**（快门次数、镜头类型、对焦模式、Picture Control 等）
- 水印文字支持 **EXIF 模板变量**（如 `{Model}`、`{FNumber}`、`{ISO}`），使用中文显示名称
- EXIF 信息树形查看面板

### 预览系统
- **实时预览**：参数变化后自动刷新预览图像
- **防抖机制**：可配置自动预览触发间隔，仅保留最新一次请求结果
- **预览降采样**：支持按百分比或固定像素值降采样，提升预览性能
- **Pan & Zoom**：支持鼠标拖拽平移和滚轮缩放预览图像
- **RGB 直方图**：浮动直方图叠加层，**可自由拖拽定位**
- 直方图显示/隐藏可切换

### 导出
- **单张导出**：将当前预览图片导出为 **JPEG 或 PNG**；JPEG 使用可配置的**有效质量**（1–100，PNG 不消费 JPEG 质量）
- **批量导出**：缩略图勾选对话框 → 选择输出目录 → **有界并发**导出（默认最多 **2 个全分辨率任务**），同名不冲突自动命名并禁止静默覆盖
- 导出进度追踪：以**成功 / 失败 / 取消 / 进行中**真实计数展示，计数守恒
- 支持取消批量导出：取消后不再启动新项，已开始项收敛为取消态，仅真实成功才提示完成
- 可配置默认输出格式（JPEG/PNG）和 JPEG 质量

### 设置系统
- 系统设置对话框（输出格式、JPEG 质量、预览参数）
- JSON 文件持久化（用户本地应用数据目录，兼容旧位置只读迁移）

---

## 技术架构

```
ImgLib.sln
├── ImgLib/                              # 核心类库（无 UI 依赖）
│   ├── ImageService.cs                  # 图片生成引擎
│   ├── ImageService.SKBitmap.cs         # 位图处理与降采样
│   ├── ImageGenerateOption.cs           # 生成参数
│   ├── ImageGenService.cs               # 公共空壳服务（兼容保留）
│   ├── WatermarkTextItem.cs             # 水印文本项
│   ├── ImgLibJsonContext.cs             # 源生成 JSON 上下文
│   ├── Models/
│   │   ├── ImageFile.cs                 # 图片文件模型（JPEG/PNG/RAW/虚拟文件）
│   │   ├── ExifInfo.cs                  # EXIF 元数据读取
│   │   ├── ExifInfo.Properties.cs       # EXIF 属性
│   │   ├── NikonExifInfo.cs             # Nikon 专属 EXIF 扩展
│   │   ├── ExifInfoFactory.cs           # EXIF 工厂
│   │   └── ArgbColor.cs                 # ARGB 颜色值对象
│   ├── Services/
│   │   ├── ColorHexParser.cs            # 颜色解析
│   │   ├── ExifFieldConfigService.cs    # EXIF 字段映射配置
│   │   ├── ThumbnailCacheService.cs     # 缩略图缓存（LRU）
│   │   └── WatermarkTemplateFormatter.cs# 水印模板格式化
│   ├── Internal/
│   │   └── BitmapOwnership.cs           # 位图所有权包装
│   └── WatermarkPipeline/               # 水印渲染管线（Command + Visitor）
│       ├── WatermarkPipeline.cs         # 管线与 WatermarkPipelineRunner（Fluent Builder）
│       ├── WatermarkRenderContext.cs    # 渲染上下文
│       ├── WatermarkRenderValidation.cs # 参数校验
│       ├── TextBlockLayout.cs           # 文本块布局
│       ├── Commands/                    # 渲染命令（虚化、阴影、文字水印等）
│       └── Visitors/                    # Skia 访问者（SkiaWatermarkRenderer 等）
│
└── ImgLib.UI/                           # 桌面应用（Avalonia UI）
    ├── Views/                           # 视图层（含 Export/、Compatibility/）
    ├── ViewModels/                      # 视图模型层（含 Design/、Preview/）
    ├── Models/                          # UI 数据模型与设置
    ├── Services/                        # 应用服务
    │   ├── Export/                      # 导出契约、路径规划、单项处理器与有界调度
    │   ├── Thumbnails/                  # 共享缩略图加载
    │   ├── SystemSettingsService.cs     # 设置访问
    │   ├── SystemSettingsStore.cs       # 设置持久化与迁移
    │   └── ToastService.cs              # 全局 Toast 通知
    ├── Behaviors/                       # Avalonia Behavior
    ├── Converters/                      # 值转换器
    ├── Messages/                        # 消息定义
    └── DesignAssets/                    # 设计时占位资源（不依赖本机路径）
```

### 设计模式
- **MVVM**：CommunityToolkit.Mvvm 源生成器（`[ObservableProperty]`、`[RelayCommand]`）
- **Command + Visitor**：水印渲染管线，支持扩展其他渲染后端
- **Fluent Builder**：`WatermarkPipelineRunner` 流式 API（`WatermarkPipeline/WatermarkPipeline.cs`）

### 技术栈

| 技术                      | 用途              |
| ------------------------- | ----------------- |
| .NET 8                    | 运行时            |
| Avalonia UI 11.3          | 跨平台桌面 UI     |
| CommunityToolkit.Mvvm 8.4 | MVVM 源生成器     |
| SkiaSharp 3.119           | 图片渲染引擎      |
| MetadataExtractor 2.8.1   | EXIF 元数据读取   |
| PanAndZoom 11.3           | 图片预览缩放/平移 |

---

## 支持平台

仅 **Windows x64** 与 **macOS Apple Silicon（arm64）** 为已验证的正式支持目标；CI 对两者执行 Release 测试、框架依赖与 Native AOT 构建，并运行 AOT Smoke。

| 平台        | 架构                       | 状态                     |
| ----------- | -------------------------- | ------------------------ |
| Windows 10+ | x64（`win-x64`）           | 已验证，正式支持         |
| macOS       | Apple Silicon（`osx-arm64`）| 已验证，正式支持        |
| Linux       | 任意                       | 未验证 / 不支持          |
| Windows     | ARM64                      | 未支持（无发布目标与验证）|

---

## 快速开始

### 环境要求
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10+（x64）或 macOS（Apple Silicon）

### 构建、测试与运行
```bash
# 克隆仓库
git clone <repo-url>
cd ImgLib

# 还原、构建与运行
dotnet restore ImgLib.sln
dotnet build ImgLib.sln -c Release
dotnet test ImgLib.sln -c Release
dotnet run --project ImgLib.UI
```

### 格式与兼容性基线
```bash
# 仅校验格式，不修改文件
dotnet format ImgLib.sln --verify-no-changes

# 校验公共 API 与已编译 XAML 绑定基线
./tests/Scripts/CompatibilityBaseline.ps1 -Mode Verify -Configuration Release
```

### 发布
```bash
# 框架依赖单文件（win-x64）
dotnet publish ImgLib.UI/ImgLib.UI.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

# Native AOT（win-x64）
dotnet publish ImgLib.UI/ImgLib.UI.csproj -c Release -r win-x64 -p:PublishAot=true -p:PublishTrimmed=true -p:TrimMode=partial -p:IsAotCompatible=true
```
> 将 `-r win-x64` 替换为 `-r osx-arm64` 可在 macOS 上发布对应目标。

### AOT Smoke 验证
```powershell
# 留空 RuntimeIdentifier 时按当前平台自动选择；也可显式指定 RID
./tests/Scripts/Run-AotSmoke.ps1 -Configuration Release -RuntimeIdentifier win-x64
```

---

## Roadmap

### v1.1 — 完善与优化

- [ ] **自定义水印图片**：支持叠加自定义 Logo / 图片水印，可调节透明度、位置和缩放
- [ ] **快捷键支持**：常用操作快捷键（打开文件夹、导出、切换面板等）
- [ ] **拖放添加图片**：支持从资源管理器拖放图片到列表
- [ ] **缩略图缓存管理界面**：支持查看缓存大小、清除缓存（缓存本身已具备容量上限）
- [ ] **最近打开的文件夹**：记录并快速切换历史文件夹

### v1.2 — 高级水印功能

- [ ] **批量水印样式**：支持对同一批图片应用不同水印样式
- [ ] **位置微调**：方向键精确调整水印位置
- [ ] **不透明度调节**：水印透明度和混合模式

### v1.3 — 编辑与处理

- [ ] **图片旋转/翻转**：预览中支持旋转和镜像翻转
- [ ] **基础调色**：亮度、对比度、饱和度调节
- [ ] **裁剪工具**：支持自由裁剪和固定比例裁剪
- [ ] **撤销/重做**：编辑操作历史栈

### v1.4 — 工作流增强

- [ ] **配置文件导入/导出**：完整设置备份和迁移
- [ ] **多语言支持**：国际化框架（i18n），英文为首批扩展语言
- [ ] **暗色模式**：深色主题支持
- [ ] **命令行导出**：支持通过 CLI 参数批量导出（用于脚本/自动化）
- [ ] **右键菜单增强**：图片列表右键菜单（重命名、删除、打开位置等）

### v2.0 — 平台扩展

- [ ] **macOS 原生适配**：macOS 原生菜单栏、文件关联
- [ ] **Linux 支持验证**：完整测试和打包（AppImage / Flatpak），当前未验证、不支持
- [ ] **Windows on ARM 原生构建**：当前无发布目标与验证，暂不支持

---

## 项目结构

```
ImgLib/
├── ImgLib/                              # 核心类库
├── ImgLib.UI/                           # Avalonia 桌面应用
├── tests/
│   ├── ImgLib.Tests/                    # 核心 xUnit 测试
│   ├── ImgLib.UI.Tests/                 # Avalonia Headless UI 测试
│   ├── ImgLib.AotSmoke/                 # 双 RID Native AOT 冒烟宿主
│   ├── Scripts/                         # 兼容基线 / 测试结果校验 / AOT Smoke 脚本
│   ├── Baselines/                       # 公共 API、XAML 绑定、发布矩阵基线
│   └── Assets/                          # 确定性测试图像与来源说明
├── ImgLib.sln                           # 解决方案文件
└── README.md
```

---

## 许可证

许可信息待确认。仓库当前未提供 `LICENSE` 文件，正式许可类型、版权主体与年份待维护者确认后补充，在此之前不构成任何许可声明。

---

*最后更新于 2026-12-02*
