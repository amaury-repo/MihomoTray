# MihomoTray

> Lightweight tray manager for Mihomo on Windows.

MihomoTray 是一个基于 C# 开发的轻量级 Windows 托盘程序，用于管理 Mihomo 内核并提供快速访问控制面板的能力。

程序专注于：

- 启动和停止 Mihomo
- 系统托盘管理
- 快速打开控制面板
- 自动管理 Web UI
- 保持与原生 Mihomo 配置兼容

不提供订阅转换、配置生成等功能，用户直接维护自己的 `config.yaml`。

---

## 功能特点

- 轻量级原生 C# 实现
- 系统托盘常驻
- 一键启动/停止 Mihomo
- 快速打开 Dashboard
- 支持自动更新组件
- 支持开机自启动
- 保持原生 Mihomo 使用方式

---

## 使用方法

### 1. 配置 Mihomo

编辑程序目录中的：

```text
config.yaml
```

按照 Mihomo 官方配置格式进行设置。

---

### 2. 启动程序

运行：

```text
MihomoTray.exe
```

程序启动后将自动驻留在系统托盘。

---

### 3. 管理 Mihomo

右键托盘图标：

- 启动 Mihomo
- 停止 Mihomo
- 打开 Dashboard
- 更新组件
- 退出程序

---

## Dashboard

可通过托盘菜单直接打开控制面板。

---

## 项目定位

MihomoTray 是一个极致轻量化的代理客户端。


---

## 系统要求

- Windows 10
- Windows 11

---

## License

MIT License
