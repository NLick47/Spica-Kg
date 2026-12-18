# Spica-Kg

Spica-Kg 是基于 [SpicaUI](https://github.com/NLick47/SpicaUI) 构建的酷狗概念版桌面客户端，目前支持 macOS 和 Windows。

[SpicaUI](https://github.com/NLick47/SpicaUI) 是一个用 C# 写的即时模式 UI 框架，追求极致的渲染效率和极小的框架体积。

## 截图

主界面：左侧导航、每日推荐列表、右侧歌词栏和底部播放条。

![Spica-Kg 主界面](docs/screenshots/home.webp)

播放页：歌词、翻译和唱片封面。

![Spica-Kg 播放页](docs/screenshots/lyrics.webp)

## 功能

- 账号：酷狗概念版扫码登录，登录后自动完成每日签到
- 内容：每日推荐、探索发现（频道 / 歌单 / 榜单）、私人 FM（红心 / 小众 / 速览）、搜索（歌曲 / 歌单 / 专辑 / 歌手）、播放历史
- 歌单与收藏：新建和删除歌单、收藏歌单、批量管理、排序和增删歌曲，支持收藏专辑和查看歌手页
- 播放：macOS 使用 AVPlayer，Windows 使用 Media Foundation；支持切歌、拖动进度、音量、循环 / 单曲 / 随机 / 顺序播放、播放队列和音质切换（标准 / 高品 / 无损 / Hi-Res）
- 歌词：歌词栏和播放页同步显示歌词与翻译，支持可拖动、锁定后鼠标穿透的桌面歌词悬浮窗
- 外观：浅色 / 深色主题，切换时带有撕裂光效过渡；窗口最小尺寸 800×560
- 桌面集成：macOS / Windows 托盘常驻和自绘托盘菜单；macOS 菜单栏歌词状态条与系统「正在播放」（控制中心 / 锁屏 / 媒体键）；Windows 接入系统媒体控制（SMTC）
- 本地数据：封面缓存自动清理，可用 `config.example.json` 或环境变量调整

## 运行

需要 .NET 10 SDK，以及仓库里的 SpicaUI 子模块：

```bash
git clone --recursive https://github.com/NLick47/Spica-Kg.git
cd Spica-Kg
dotnet run --project src/Spica-Kg -c Release
```

如果克隆时没有带子模块，先补一下：

```bash
git submodule update --init --recursive
```

首次启动会显示登录二维码，用酷狗概念版 App 扫码即可。登录会话、播放状态和封面缓存保存在 `~/.spica-kg/` 下。

## 离线运行与测试

不登录也可以使用录制的接口快照（fixture）跑界面和交互，适合调试和回归：

```bash
SPICA_KG_BACKEND=fixture SPICA_HEADLESS=1 \
SPICA_SHOT=/tmp/kg.bmp \
dotnet run --project src/Spica-Kg -c Release
```

交互场景在 `tests/scenarios/`，会对比命中区域、滚动和文本 dump：

```bash
dotnet build src/Spica-Kg/Spica-Kg.csproj -c Debug
tools/spica-scenarios.sh
```

加 `--record` 可以重新记录本地基线。响应式布局检查：

```bash
dotnet build src/Spica-Kg/Spica-Kg.csproj -c Release
tools/spica-responsive.sh
```

协议、播放和封面缓存的测试：

```bash
dotnet run --project tests/WireTests/SpicaKg.WireTests.csproj
dotnet run --project tests/PlaybackTests/SpicaKg.PlaybackTests.csproj
dotnet run --project tests/CacheTests/SpicaKg.CacheTests.csproj
```

Windows 自包含发布（默认输出到 `dist/Spica-Kg-win-x64`）：

```bash
tools/publish-windows.sh
```

## 发布 CI

`.github/workflows/release.yml` 支持在 Actions 中手动触发：

- `version` 填 `x.y.z`（可带 `v` 前缀）；留空则在最新 `vX.Y.Z` 标签上把 patch 位 +0.0.1，没有标签时从 `0.1.0` 开始；Release 标签使用 `v` 前缀（如版本 `0.2.0` 对应标签 `v0.2.0`）
- 开启 `dry_run` 时只构建并上传 Actions artifact，不创建 GitHub Release
- 产物：`Spica-Kg-<version>-win-x64.zip`、`Spica-Kg-<version>-macos-arm64.dmg`、`Spica-Kg-<version>-macos-x64.dmg`
- macOS 会打包为 `Spica-Kg.app`，执行 ad-hoc `codesign` 签名并校验后再生成 dmg；本地可用 `tools/package-macos.sh VERSION PUBLISH_DIR OUT_DIR` 复现

## 配置文件

可以复制 `config.example.json` 到 `~/.spica-kg/config.json`，调整封面缓存的清理策略、容量和保留天数；对应的环境变量见 `src/Spica-Kg/Backend/Kugou/CoverCacheOptions.cs`。

## 许可证

MIT
