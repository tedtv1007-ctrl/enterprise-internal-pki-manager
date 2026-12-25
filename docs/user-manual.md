# Enterprise Internal PKI Manager — 使用手冊

> **版本**: v2.0.0  
> **UI 框架**: Radzen Blazor 8.0.0（Material 主題）  
> **平台**: .NET 10 Blazor Server + WebAssembly（InteractiveAuto）  
> **最後更新**: 2026-03-29

---

## 目錄

1. [系統概觀](#1-系統概觀)
2. [儀表板（Dashboard）](#2-儀表板dashboard)
3. [憑證清單（Certificate Inventory）](#3-憑證清單certificate-inventory)
4. [部署中心（Deployment Center）](#4-部署中心deployment-center)
5. [代理程式管理（Agent Management）](#5-代理程式管理agent-management)
6. [系統架構](#6-系統架構)
7. [快速入門](#7-快速入門)
8. [常見問題](#8-常見問題)

---

## 1. 系統概觀

Enterprise Internal PKI Manager 是一套企業內部憑證生命週期管理平台，提供：

- **憑證發行與管理**：透過 ADCS（Active Directory Certificate Services）整合，統一管理內部 X.509 憑證
- **自動化部署**：將憑證自動部署至 Windows 伺服器、Linux 節點、F5 負載平衡器等目標
- **PQC 準備度追蹤**：監控後量子密碼學（Post-Quantum Cryptography）遷移進度
- **Agent 監控**：即時追蹤散佈於企業網路中的收集器代理程式狀態

### 導覽列

系統左側導覽列提供四個主要功能區域：

| 圖示 | 選項 | 說明 |
|------|------|------|
| 📊 | **Overview** | 系統儀表板總覽 |
| 🔒 | **Inventory** | 憑證清單與搜尋 |
| 🚀 | **Deployments** | 部署作業管理 |
| 💻 | **Agents** | 代理程式監控 |

### 頂部狀態列

頁面右上角顯示即時系統狀態：
- **SYSTEMS ONLINE**（綠色）：所有後端服務正常運行
- **PQC READY**（藍色）：系統支援後量子密碼學演算法

---

## 2. 儀表板（Dashboard）

![儀表板畫面](screenshots/01-dashboard.png)

儀表板是登入後的首頁，提供系統全貌的即時摘要。

### 2.1 統計卡片

頂部四張統計卡片顯示關鍵指標：

| 卡片 | 說明 | 注意事項 |
|------|------|----------|
| **Total Certificates** | 系統管理的憑證總數 | — |
| **Expiring Soon (30d)** | 30天內即將到期的憑證數（橘色警示） | 數字 > 0 表示需要立即處理 |
| **Active Agents** | 目前在線的代理程式數量（綠色） | — |
| **PQC-Ready Certs** | 已遷移至後量子密碼學演算法的憑證數 | — |

### 2.2 系統健康度

左側面板以進度條顯示四項健康指標：

- **Certificate Coverage**：憑證覆蓋率（受管理端點中已安裝有效憑證的比例）
- **Agent Connectivity**：代理程式連線率（在線 Agent 佔總數比例）
- **PQC Migration Progress**：PQC 遷移進度（PQC 憑證佔總憑證比例）
- **Deployment Success Rate**：部署成功率

### 2.3 快速操作

右側面板提供三個常用功能的快速入口：

- **Request New Certificate**：跳轉至憑證清單頁面，開始申請新憑證
- **Manage Deployments**：跳轉至部署中心
- **View Agents**：跳轉至代理程式管理

---

## 3. 憑證清單（Certificate Inventory）

![憑證清單畫面](screenshots/02-certificates.png)

此頁面列出所有受管理的 X.509 憑證，支援搜尋、排序與狀態篩選。

### 3.1 功能區域

- **Request New Cert 按鈕**（右上角紫色按鈕）：發起新的憑證簽發請求。請先在使用憑證的伺服器上產生金鑰與 CSR，再貼上 CSR（PEM 格式）、填寫申請人並選擇模板。私鑰不需上傳
- **搜尋框**：輸入 Common Name 或 Thumbprint 進行即時篩選
- **憑證計數**：左上角顯示當前顯示的憑證數量

### 3.2 資料欄位

| 欄位 | 說明 |
|------|------|
| **Common Name** | 憑證主體名稱（CN），下方灰色小字為 Thumbprint 摘要 |
| **Status** | 憑證狀態徽章：<br>🟢 **ACTIVE**（綠色）= 有效<br>🔴 **EXPIRED**（紅色）= 已過期 |
| **Algorithm** | 加密演算法（RSA、ML-KEM-768 等） |
| **Key Size** | 金鑰長度（bits） |
| **Expiration** | 到期日期，附帶警示：<br>🟡 **N d**（黃色）= N 天後到期<br>🔴 **EXPIRED**（紅色）= 已過期 |
| **PQC** | 後量子標記：<br>🔵 **PQC**（藍色）= PQC 演算法<br>灰色 **Legacy** = 傳統演算法 |
| **Actions** | 操作按鈕：👁 檢視 / 🚀 部署 / 🔄 續期 |

### 3.3 搜尋功能

在搜尋框中輸入文字會即時過濾憑證列表：
- 支援 Common Name 模糊匹配
- 支援 Thumbprint 模糊匹配
- 不區分大小寫

---

### 3.4 主機憑證（Host Certificates）

列出每台主機憑證存放區中的憑證，以及它們的來源。Collector 每小時更新一次。

| 欄位 | 可能的值 |
|------|----------|
| **Issued by**（誰簽發） | Microsoft、Public CA（外部機構）、Company CA（企業 CA）、Self-signed（自簽）、Unknown |
| **Installed by**（如何安裝） | Windows、Group Policy、Active Directory、PKI Manager、Unknown (possibly manual) |

- **UNRECOGNIZED ROOT**：主機信任這個根憑證，但找不到來源。持有它的人可以冒充任何網站，請優先確認。
- Windows 不記錄是誰安裝憑證，因此 `Unknown` 只表示「沒有找到其他來源」，不代表一定是使用者安裝的。
- 發布在 Active Directory 的企業 CA 會自動辨識。其他企業根憑證請把指紋加入 Portal 設定 `Portal:EnterpriseRootThumbprints`，下次掃描後生效。
- 使用者的根憑證只有在該使用者登入時才讀得到；登出期間會保留上次的結果，請參考 **Last seen**。
- 使用者存放區的名稱包含 Windows 使用者資料夾名稱（例如 `User:alice/Root`），屬於個人資料，請依公司規定告知使用者。

---

### 3.5 到期通知

Portal 每小時檢查一次，在憑證到期前 30、14、7、1 天以及到期後各通知一次，透過 Email、Teams 或兩者送出。同時到達的提醒會合併成一則。

- **範圍**：憑證清單中未撤銷的憑證，以及主機信任的企業 CA。Collector 找到的憑證若已從主機移除，就不再通知。
- **日期以 UTC 計算**，因此台灣通常在上午 8 點到 9 點之間收到。
- 送出失敗時每小時重試，不影響另一個管道。

**設定**（環境變數，完整範例見 `.env.sample`；修改後重新啟動 Portal）：

| 設定 | 說明 |
|------|------|
| `Portal__Notifications__Email__Host`、`Port`、`Security`、`From`、`To__0`、`To__1`… | 公司郵件伺服器與收件人 |
| `Portal__Notifications__Email__UserName`、`Password` | 伺服器需要登入時才填 |
| `Portal__Notifications__TeamsWebhookUrl` | 在 Teams 頻道的「工作流程」建立「收到 Teams webhook 要求時張貼到頻道」，複製產生的網址。這是機密，請勿寫入版本控制 |
| `Portal__Notifications__DaysBefore__0`、`__1`… | 自訂提醒天數，預設 30、14、7、1 |

**測試**：以下指令會送出測試訊息，並回報每個管道是否成功。

```bash
curl -X POST http://localhost:5069/api/notifications/test -H "Authorization: Bearer $PORTAL_TOKEN"
```

---

## 4. 部署中心（Deployment Center）

![部署中心畫面](screenshots/03-deployments.png)

管理憑證部署作業的核心頁面，追蹤每個部署任務的執行狀態。

### 4.1 狀態摘要卡片

頂部四張卡片即時統計各狀態的部署任務數：

| 卡片 | 顏色 | 說明 |
|------|------|------|
| **Completed** | ✅ 綠色 | 已成功完成的部署 |
| **In Progress** | 🔵 藍色 | 正在執行中的部署 |
| **Pending** | ⏳ 橘色 | 等待執行的部署 |
| **Failed** | ❌ 紅色 | 執行失敗的部署 |

### 4.2 部署作業表格

| 欄位 | 說明 |
|------|------|
| **Created** | 任務建立時間（日期 + 時間） |
| **Target Host** | 目標主機名稱（含電腦圖示） |
| **Store Location** | 憑證存放位置（如 `My/LocalMachine`、`/etc/pki/tls/certs/`） |
| **Certificate** | 關聯的憑證 ID（前8碼） |
| **Status** | 狀態徽章：COMPLETED / INPROGRESS / PENDING / FAILED |
| **Details** | 完成時間（綠色）或錯誤訊息（紅色） |

### 4.3 操作功能

- **Refresh 按鈕**（右上角）：手動重新載入部署任務清單
- 點擊表格標題列可依該欄位排序

### 4.4 部署目標類型

系統支援多種部署目標：

| 目標類型 | 範例 | Store Location 格式 |
|----------|------|---------------------|
| Windows IIS | `WIN-IIS-PROD-02` | `My/LocalMachine` |
| Linux 伺服器 | `K8S-WORKER-07` | `/etc/pki/tls/certs/` |
| F5 負載平衡器 | `F5-LB-EDGE-01` | `clientssl/api-gateway` |
| PostgreSQL | `K8S-WORKER-07` | `/var/lib/postgresql/certs/` |

---

## 5. 代理程式管理（Agent Management）

![代理程式管理畫面](screenshots/04-agents.png)

監控與管理散佈於企業網路中的收集器代理程式。

### 5.1 摘要資訊

頁面右上角顯示即時統計：
- **N online**（綠色徽章）：在線代理程式數
- **/ M total**：代理程式總數

### 5.2 代理程式卡片

每個代理程式以獨立卡片呈現，包含：

| 資訊 | 說明 |
|------|------|
| **主機名稱** | 代理程式所在主機（粗體） |
| **Agent 類型** | Windows Agent / Linux Agent / F5 Agent |
| **狀態徽章** | 🟢 **ONLINE**（綠色）= 在線<br>🔴 **OFFLINE**（紅色）= 離線 |
| **IP Address** | 代理程式的網路位址 |
| **Last Heartbeat** | 最後心跳時間（相對時間格式）：<br>綠色 = 5分鐘內<br>紅色 = 超過5分鐘 |

### 5.3 判斷邏輯

- **ONLINE**：最後心跳在 5 分鐘以內
- **OFFLINE**：最後心跳超過 5 分鐘

### 5.4 操作按鈕

每張卡片底部提供：
- **Logs**：檢視該代理程式的執行日誌
- **Restart**：遠端重啟代理程式

---

## 6. 系統架構

```
┌─────────────┐     ┌─────────────┐     ┌──────────────────┐
│  Portal.UI  │────▶│   Portal    │────▶│     Gateway       │
│  (Blazor)   │     │  (REST API) │     │ (ADCS Integration)│
└─────────────┘     └─────────────┘     └──────────────────┘
                           │                       │
                           ▼                       ▼
                    ┌─────────────┐         ┌────────────┐
                    │  Collector  │         │  ADCS / CA  │
                    │  (Agent)    │         │  (Windows)  │
                    └─────────────┘         └────────────┘
```

| 元件 | 說明 |
|------|------|
| **Portal.UI** | Blazor 前端介面（本手冊所述的使用者介面） |
| **Portal** | 業務邏輯 API，處理憑證、部署、代理程式管理 |
| **Gateway** | CA 整合閘道，負責與 ADCS 通訊，含速率限制和認證 |
| **Collector** | 代理程式，部署在各伺服器上，負責憑證掃描與部署執行 |
| **WindowsAgent** | Windows 專用代理，透過 DCOM 與 ADCS 互動 |

---

## 7. 快速入門

### 7.1 啟動系統

```bash
# 1. 啟動 Portal API
cd src/Portal
dotnet run

# 2. 啟動 Gateway
cd src/Gateway
dotnet run

# 3. 啟動 Portal UI
cd src/Portal.UI/Portal.UI
dotnet run
```

預設 URL：
- **Portal UI**：`http://localhost:5261`
- **Portal API**：`http://localhost:5069`
- **Gateway**：`http://localhost:5001`

### 7.2 使用 Docker Compose

```bash
docker-compose up -d
```

### 7.3 基本操作流程

1. 開啟瀏覽器連線至 `http://localhost:5261`
2. 儀表板顯示系統概況
3. 點擊左側導覽列的 **Inventory** 查看憑證
4. 點擊 **Request New Cert** 開始申請新憑證
5. 在 **Deployments** 頁面追蹤部署進度
6. 在 **Agents** 頁面確認代理程式狀態

---

## 8. 常見問題

### Q: 儀表板數字顯示為 0？
**A**: 系統啟動後需要 Portal API 提供數據。請確認 Portal API 服務正在運行，並檢查 `appsettings.json` 中的 `PortalApi:BaseUrl` 設定。若 API 無法連線，頁面會顯示「Data unavailable」錯誤。

### Q: 代理程式顯示 OFFLINE？
**A**: 當代理程式超過 5 分鐘未發送心跳，即判定為離線。請檢查：
- 代理程式服務是否正在運行
- 網路連線是否正常
- Portal API 的防火牆規則是否允許代理程式連入

### Q: 搜尋功能沒有反應？
**A**: 搜尋為前端即時過濾，確認已正確載入頁面資料。若頁面顯示載入指示器（旋轉圓圈），表示 API 連線可能有問題。

### Q: 部署任務狀態卡在 INPROGRESS？
**A**: 部署由目標主機上的 Collector Agent 執行。請確認：
- 目標主機的 Agent 顯示為 ONLINE
- Agent 有權限存取指定的 Store Location
- 網路連線正常

### Q: 如何新增 PQC 演算法支援？
**A**: 系統已支援 ML-KEM-768（CRYSTALS-Kyber）等後量子演算法。在申請憑證時選擇 PQC 演算法模板即可。儀表板的 PQC Migration Progress 指標會自動追蹤遷移進度。

### Q: 系統支援哪些瀏覽器？
**A**: 支援所有現代瀏覽器：
- Chrome 90+
- Firefox 90+
- Edge 90+
- Safari 15+

---

> **技術支援**：如遇到系統問題，請聯絡 IT 安全團隊或提交 GitHub Issue。
