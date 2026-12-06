# V-ResQ Unified Operation V3 — Rollback Guide (Phase O20)

## 1. Unity Rollback (`D:\Desktop\VResQ-teleoperation`)
- **Option A — Scene File Rollback**: Restore the pre-V3 snapshot of `SampleScene.unity`:
  ```powershell
  Copy-Item "D:\Desktop\VResQ-teleoperation\Logs\rollback\SampleScene.unity.pre_v3.bak" "D:\Desktop\VResQ-teleoperation\Assets\Scenes\SampleScene.unity" -Force
  ```
- **Option B — Full Git Branch Rollback**: Switch back to the verified V2 branch:
  ```powershell
  cd D:\Desktop\VResQ-teleoperation
  git checkout feat/unity-v2-dynamic-networking
  ```
- **Option C — In-Scene Removal**: Delete only the single `UnifiedOperationV3_Module` root GameObject in `SampleScene.unity` and save.

## 2. Web Dashboard Rollback (`D:\Desktop\vresq_node_zero`)
- **Option A — Static File Rollback**: Restore pre-V3 `index.html` and remove `unified_operation_v3.js`:
  ```powershell
  Copy-Item "D:\Desktop\vresq_node_zero\reports\rollback\index.html.pre_v3.bak" "D:\Desktop\vresq_node_zero\jetson\static\index.html" -Force
  Remove-Item "D:\Desktop\vresq_node_zero\jetson\static\unified_operation_v3.js" -ErrorAction SilentlyContinue
  ```
- **Option B — Git Branch Rollback**: Return to stable RC branch `feat/rescue-platform-v3`:
  ```powershell
  cd D:\Desktop\vresq_node_zero
  git checkout feat/rescue-platform-v3
  ```
- Backend Python code and ESP32 firmware were **never modified** and require zero rollback.
