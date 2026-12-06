# V-ResQ Unified Operation V3.1 — Visual & Functional UX Audit (Task 1)

## 1. Confirmed Defects Identified in Pre-V3.1 Screenshots & Fixes Verified
| ID | Surface | Observed Defect (Before V3.1) | V3.1 Fix Implemented | Verified In (After V3.1) |
|---|---|---|---|---|
| **U-1** | Unity `SampleScene.unity` | `UnifiedTopBar` overlapped original HUD top header (`Live..Settings`) causing double text bleed-through | Lifted `UnifiedTopBar` (`y=+386`) & `UnifiedTabBar` (`y=+326`) with solid opaque (`alpha=1.0`) navy/graphite fills | `v31_layout_pilot.png`, `v31_layout_commander.png` |
| **U-2** | Unity `SampleScene.unity` | `PHYS AUTO: OFF` wrapped onto line 2 colliding with `PILOT` button | Shortened single-line format (`V-RESQ V3.1 \| {layout} \| {fleet} \| {conn} \| AUTO:OFF`) with `NoWrap` + `Ellipsis` | All 6 `v31_layout_*.png` |
| **U-3** | Unity `SampleScene.unity` | Semi-transparent `UnifiedDrawerPanel` (`1380px`) bled over left/right HUD wings (`LOCAL MAP`, `IMU TWIN`) | Solid opaque `#0B1120` panel with `#38BDF8` border, default `980px` centered width (`EXPAND` toggles to `1240px`) | `v31_layout_commander.png`, `v31_layout_engineering.png` |
| **U-4** | Unity `SampleScene.unity` | Bottom action bar button `[Y]` showed Thai missing-glyph tofu boxes (`🌐 รอบนอก/กล้อง [Y]`) | Sanitized to crisp ASCII `[CAM] EXT/INT [Y]` alongside `[CFG] CONFIG` (`0` U+2699 glyphs) | All 6 `v31_layout_*.png` |
| **W-1** | Web `GET /` (`Network` tab) | Raw pretty-printed JSON dump inside `<pre>` in `web_v3_operation_network_hybrid.png` | Replaced with structured key-value Network card + live Unified Operational Timeline card | `web_v31_layout_hybrid.png` |
| **W-2** | Web `GET /` (`System` tab & Toolbar) | Lacked 14-check readiness scorecard and customizable workspace controls (`SIDEBARS`, `FULL CAM`, `RESET`) | Added 2-column 14-check Hardware & Mission Readiness scorecard + toolbar workspace buttons + live CSI camera verification | `web_v31_layout_engineering.png`, `web_v31_layout_pilot.png` |

## 2. Residual Non-Blocking Legacy Artifacts (Disclosed Honestly)
- The untouched original right-side `RescueRobotVRHUD` panel (`MISSION ASSESSMENT`) retains legacy serialized Thai placeholder text & default `12.4 V (92%)` prior to live override; the Unified V3.1 `Telemetry` & `System` panels strictly enforce `UNAVAILABLE` for unmeasured battery/sensors.
