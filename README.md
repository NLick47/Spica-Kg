# Spica-Kg

Spica-Kg 是一个基于 [SpicaUI](https://github.com/NLick47/SpicaUI) 的酷狗概念版桌面客户端，支持 macOS 和 Windows

## 功能

- 自动签到：每天自动领取酷狗概念版听歌 VIP
- 小窗口模式：紧凑的悬浮播放条，支持逐字歌词、纯净无歌词模式、置顶、音质/播放模式/双语歌词/音量与播放队列
- 桌面歌词：独立歌词悬浮窗，支持拖动、调节字号、开关翻译，锁定后鼠标穿透
- macOS 菜单栏歌词：显示当前歌词和逐字进度，长句自动滚动，悬停切换为播放控制，可隐藏为纯图标
- macOS 系统集成：接入系统「正在播放」，支持控制中心、锁屏和媒体键
- Windows 系统集成：关闭窗口后驻留托盘，自绘托盘面板支持进度拖动、播放控制、桌面歌词开关，并接入系统媒体控制（SMTC）
- 主题切换：浅色 / 深色主题之间切换

## 截图

![](docs/screenshots/home.webp)

![](docs/screenshots/lyrics.webp)

## 本地存储位置

所有本地数据都保存在用户目录下的 `.spica-kg` 文件夹中：

- macOS：`~/.spica-kg/`
- Windows：`%USERPROFILE%\.spica-kg\`，一般是 `C:\Users\<用户名>\.spica-kg\`

文件夹里的内容：

- `state.json`：播放历史、喜欢 / 收藏、搜索历史、播放队列与续播状态、播放模式、音量、主题、歌词、桌面歌词、macOS 菜单栏歌词设置、签到记录等
- `session.json`：登录会话
- `config.json`：可选的配置文件，用来调整封面缓存策略
- `covers/`：封面缓存图片
