# Spica-Kg

Spica-Kg 是一个基于 [SpicaUI](https://github.com/NLick47/SpicaUI) 的酷狗概念版桌面客户端，支持 macOS 和 Windows

## 截图

![](docs/screenshots/home.webp)

![](docs/screenshots/lyrics.webp)

## 本地存储位置

所有本地数据都保存在用户目录下的 `.spica-kg` 文件夹中：

- macOS：`~/.spica-kg/`
- Windows：`%USERPROFILE%\.spica-kg\`，一般是 `C:\Users\<用户名>\.spica-kg\`

文件夹里的内容：

- `state.json`：播放历史、喜欢 / 收藏、搜索历史、播放队列与续播状态、播放模式、音量、主题、歌词和桌面歌词设置、签到记录等
- `session.json`：登录会话
- `config.json`：可选的配置文件，用来调整封面缓存策略
- `covers/`：封面缓存图片

## 配置文件

可以把仓库里的 `config.example.json` 复制到本地存储目录并改名为 `config.json`，按需调整封面缓存：

```json
{
  "coverCache": {
    "cleanup": "auto",
    "maxMB": 512,
    "keepMB": 384,
    "maxFiles": 3000,
    "keepFiles": 2400,
    "ttlDays": 180,
    "recentProtectDays": 7,
    "removeLegacy": true,
    "verbose": false
  }
}
```

- `cleanup`：清理方式；`auto` 表示启动时清理并在新增缓存文件后增量清理，`startup` 只在启动时清理，`off` 关闭清理
- `maxMB`：封面缓存占用的最大空间，单位 MB，超过后会触发清理
- `keepMB`：清理后希望保留的缓存大小，单位 MB
- `maxFiles`：封面缓存文件数的上限
- `keepFiles`：清理后希望保留的文件数量
- `ttlDays`：封面多久没有被访问后可以清理，`0` 表示不按时间清理
- `recentProtectDays`：因为空间或文件数超限而清理时，最近多少天内访问过的文件尽量保留
- `removeLegacy`：是否清理旧版本遗留的封面缓存目录
- `verbose`：清理时是否在终端输出清理信息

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

首次启动会显示登录二维码，用酷狗概念版 App 扫码即可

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

加 `--record` 可以重新记录本地基线；响应式布局检查：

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

## 许可证

MIT
