# MCDU Variant Support — STEP 2: Meta MCDU Panel (multi-instance)

> Prerequisite: STEP 1 complete and validated (Captain + FO single instances work).
> Goal: a single "virtual" meta panel detects all connected WinWing MCDU devices
> and spawns one unit-aware `McduPanelHandler` per device.

---

## 1. Hosting model (confirmed)
- DI collects all `IPanelHandler` into `IEnumerable<IPanelHandler>`.
- `PanelHostedService.StartAsync` → `ConnectAsync` on each (parallel `Task.WhenAll`);
  `StopAsync` → `DisconnectAsync` on each.
- A meta panel is simply one more `IPanelHandler` that owns child handlers.

## 2. Current problem this replaces
`Program.cs` registers TWO `McduPanelHandler`s (`"MCDU"` and `"MCDU2"`), both
calling `FindAndOpen(vid, ProductId)`. With auto-scan they race for the SAME
device. The meta panel assigns each detected PID to exactly one child.

## 3. New type: `McduMetaPanelHandler : IPanelHandler`
- Registered ONCE in DI (replaces both current MCDU registrations).
- `PanelName => "MCDU"`; `IsConnected => _children.Any(c => c.IsConnected)`.
- Dependencies: `IXPlaneWebConnector`, `IConfiguration`, `ILoggerFactory`
  (or `IServiceProvider`) — needed to build children.
- `ConnectAsync(ct)`:
  1. For each `(pid, name, mask)` in `McduConstants.KnownDevices`, check presence:
	 `DeviceList.Local.GetHidDevices(vid, pid).Any()`.
  2. For each present device → derive `McduUnit` from mask → construct a child
	 `McduPanelHandler` bound to that **specific PID + unit**.
  3. `await Task.WhenAll(_children.Select(c => c.ConnectAsync(ct)))`.
  4. If none present: log warning, stay alive.
- `DisconnectAsync()`: fan out to children; then `DisposeAsync` each.

## 4. Child handler changes (`McduPanelHandler`)
- Add constructor params to bind a specific device + unit:
  `McduPanelHandler(..., int forcePid, McduUnit unit, string panelName)`.
- Use `WinWingMcduHidDevice.FindAndOpen(vid, forcePid)` (already supports forcePid)
  so each child opens its OWN device — no racing.
- `_unit` comes straight from the injected value → the Step 1 ordering-bug fix is
  reinforced (unit known before `base.ConnectAsync`).
- No `McduDisplayComposer` change: each child owns its own composer instance keyed
  by MCDU1-based `capturedBase`; `static _layerDefs` stays a safe shared template.

## 5. `Program.cs`
- REMOVE:
  - `AddSingleton<IPanelHandler, McduPanelHandler>();`
  - `AddSingleton<IPanelHandler>(sp => new McduPanelHandler(..., "MCDU2"));`
- ADD:
  - `AddSingleton<IPanelHandler, McduMetaPanelHandler>();`
- Children are created by the meta panel (not DI).

## 6. Configuration
- Per-unit sections keyed by child `PanelName` (`Panels:MCDU`, `Panels:MCDU2`,
  `Panels:MCDU3`) if per-unit brightness/enable is desired.
- Device selection handled by the meta panel → children no longer rely on
  `VendorId/ProductId` auto-scan.

## 7. Edge cases / deferred
- Hot-plug of a NEW unit after startup: existing per-child reconnect loop covers
  drop/re-attach of a known unit; re-scanning for a brand-new unit is deferred.
- Zero devices: meta connects with no children.
- Decide `IsConnected` aggregation semantics (Any vs All).

## 8. Checklist
- [x] Add `McduMetaPanelHandler : IPanelHandler`.
- [x] Add child constructor (`forcePid` + `McduUnit`).
- [x] Meta enumerates `KnownDevices`, creates one child per present device.
- [x] Forward Connect/Disconnect/Dispose; aggregate `IsConnected`.
- [x] Swap DI registrations in `Program.cs`.
- [ ] Test: Captain-only, FO-only, Captain+FO simultaneously.

## 9. Notes
- Copyright headers on new/edited files: **2026**.
