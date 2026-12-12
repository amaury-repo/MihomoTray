# MihomoTray

> A lightweight tray manager for Mihomo on Windows.

MihomoTray 是一个基于 C# 开发的轻量级 Windows 托盘程序，用于管理 Mihomo 内核并提供快速访问控制面板的能力。

主要功能：

- 启动和停止 Mihomo
- 系统托盘管理
- 快速打开控制面板
- 自动管理 Web UI
- 保持与原生 Mihomo 配置兼容

去除订阅管理、规则生成等附加功能，专注于 Mihomo 本身。

---

## 功能特点

- 无需安装
- 轻量级原生 C# 实现
- 系统托盘常驻
- 一键启动/停止 Mihomo
- 快速打开 Dashboard
- 支持自动更新组件
- 保持原生 Mihomo 配置结构

---

## 使用方法
### 1. 下载并解压

从 Releases 下载最新版本后解压。

目录结构示例：

```text
release20261212/
└── MihomoTray/
    ├── MihomoTray.exe
    ├── config.yaml
    ├── providers/
    └── ui/
```

---

### 2. 配置 Mihomo

编辑程序目录中的：

```yaml
config.yaml
```

## 📄 配置模板

Release 中提供了一份经过长期自用和持续优化的 `config.yaml` 配置模板。

特点：

- 基于 Mihomo 最新配置规范
- 默认启用 TUN 模式
- 优化 DNS 解析策略
- 使用 GeoSite / GeoIP 规则集管理
- 适合作为个人长期使用的基础配置


以下配置片段为模板中必须修改的位置，并非完整配置文件。

<details>
<summary><strong>查看模板需要修改的配置项</strong></summary>

```yaml
# ===== VPS节点配置 =====

# 请参阅对应协议官方文档补充参数
proxies:
  - {name: 'vps-vless'}
  - {name: 'vps-hy2'}

# ===== 策略组配置 =====

proxy-groups:
  # 主代理选择
  # 自行选择走 VPS 或机场节点
  - name: PROXY
    type: select
    proxies:
      - VPS
      - AirportTW
      - AirportHK

  # VPS 节点组
  - name: VPS
    type: select
    proxies:
      - "vps-vless"
      - "vps-hy2"

# 可聚合多个机场
# 使用正则表达式筛选所需节点
  # 台湾节点组
  - name: AirportTW
    type: select
    use:
      - Airport1
      - Airport2
    filter: "(?i)(tw)"

  # 香港节点组
  - name: AirportHK
    type: select
    use:
      - Airport1
      - Airport2
    filter: "(?i)(hk)"

# ===== 机场订阅 =====
# 填入订阅地址到url, 自定义保存的文件名
proxy-providers:
  Airport1:
    type: http
    url: https://
    interval: 3600
    path: ./providers/Airport1.yaml
    health-check:
      enable: true
      interval: 300
      url: https://cp.cloudflare.com/generate_204
      expected-status: 204

  Airport2:
    type: http
    url: https://
    interval: 3600
    path: ./providers/Airport2.yaml
    health-check:
      enable: true
      interval: 300
      url: https://cp.cloudflare.com/generate_204
      expected-status: 204

# ===== 自定义规则 =====
# 默认使用PROXY主代理, 可自行根据需要修改为其他节点组
rules:
  # 替换为你的 VPS 公网 IP
  # 防止代理自身进入代理循环
  - IP-CIDR,xxx.xxx.xxx.xxx/32,DIRECT,no-resolve

  # 广告规则
  # 默认直连，可根据需求修改为 REJECT
  - GEOSITE,category-ads-all,DIRECT
```

</details>

---

### 3. 启动程序

运行：

```text
MihomoTray.exe
```

程序启动后将自动驻留在系统托盘。

---

### 4. 管理 Mihomo

右键托盘图标：

- 启动 Mihomo
- 停止 Mihomo
- 打开 Dashboard
- 更新组件
- 退出程序

---

## Dashboard

程序默认使用 MetaCubeXD，可通过托盘菜单一键打开控制面板。

无需额外下载或部署 Dashboard。

---

## 项目定位

MihomoTray 并不是一个功能繁杂的代理客户端。

它专注于一件事：

> 让 Mihomo 在 Windows 上运行得更简单。

用户维护自己的 `config.yaml`，程序负责 Mihomo 的运行与托盘管理。

---

## 系统要求

- Windows 10
- Windows 11

---


## 致谢

- MetaCubeXD

## License

MIT License
