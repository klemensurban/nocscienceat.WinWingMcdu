# MCDU Variant Support — STEP 1: Single Unit-Aware Instance

> Scope: `nocscienceat.WinWingMcdu` (single instance only).
> Goal: one `McduPanelHandler` correctly drives Captain (MCDU1), First Officer
> (MCDU2), or Observer (MCDU3) based on the connected/configured device.
> Test path: externally configure the hardware role → Captain (works today) → FO.
> Observer (MCDU3) cannot be bench-tested now (needs a different sim model) but is
> implemented via the same code path; if FO works, Observer will too.
> Step 2 (meta panel spawning multiple instances) is deferred → see `MCDUx-Step2.md`.

---

## 1. Confirmed facts (from analysis)
- ToLiss unit tokens: `MCDU1`=Captain, `MCDU2`=First Officer, `MCDU3`=Observer.
- Device identification is complete: `McduDeviceMask` (`Captain/FirstOfficer/Observer`)
  and `McduConstants.KnownDevices` (PIDs `0xBB36`/`0xBB3E`/`0xBB3A`).
- Routing collapses everything to `bool _isFo` → Observer treated as Captain, and
  only the FO *display* path switches.
- **Ordering bug (CONFIRMED):** `PanelHandlerBase.ConnectAsync` calls
  `RegisterDataRefsAndCommands()` (line 87) BEFORE `OnConnectedAsync()` (line 91),
  but `_isFo` is set inside `OnConnectedAsync`. → commands + `VertSlewKeys` are
  ALWAYS registered as MCDU1, even for the FO. Must be fixed in Step 1.

---

## 2. Changes

### 2.1 `Hardware/McduEnums.cs` — add unit enum
```csharp
public enum McduUnit
{
	Captain      = 1, // AirbusFBW/MCDU1*
	FirstOfficer = 2, // AirbusFBW/MCDU2*
	Observer     = 3  // AirbusFBW/MCDU3*
}
```

### 2.2 `Hardware/WinWingMcduHidDevice.cs` — expose the unit
```csharp
public McduUnit Unit =>
	DeviceMask.HasFlag(McduDeviceMask.FirstOfficer) ? McduUnit.FirstOfficer :
	DeviceMask.HasFlag(McduDeviceMask.Observer)     ? McduUnit.Observer     :
													  McduUnit.Captain;
```
(Keep `IsFirstOfficer` temporarily or remove after refactor.)

### 2.3 `Panels/McduPanelHandler.cs` — replace `_isFo` with a unit + token
```csharp
private McduUnit _unit = McduUnit.Captain;
private string UnitToken => $"MCDU{(int)_unit}";   // "MCDU1" | "MCDU2" | "MCDU3"
```

### 2.4 FIX THE ORDERING BUG — `_unit` must be known before registration
Because `RegisterDataRefsAndCommands()` runs first, `_unit` must be resolved
before `base.ConnectAsync()`. For Step 1 (single instance), the simplest robust
option: resolve the unit from the configured/enumerated PID early.

Recommended approach for Step 1:
- Override `ConnectAsync` (or add a pre-register hook) that determines `_unit`
  BEFORE calling `base.ConnectAsync()`:
  - If `_config.ProductId != 0`: look it up in `McduConstants.KnownDevices` to get
	the mask → `_unit`.
  - If `_config.ProductId == 0`: enumerate `KnownDevices` against the USB bus
	(`DeviceList.Local.GetHidDevices(vid, pid)`) and pick the first present → `_unit`.
  This is a *lightweight* enumeration (no stream open); the full `FindAndOpen`
  still happens later in `OnConnectedAsync`.
- Remove the late `_isFo = _hidDevice.IsFirstOfficer;` assignment (or replace with
  a consistency assert that `_hidDevice.Unit == _unit`).

### 2.5 `Panels/McduPanelHandlerRegDataRefCommand.cs` — use the token
```csharp
string mcdu = UnitToken;   // was: _isFo ? "MCDU2" : "MCDU1"
// AirbusFBW/{mcdu}... command + VertSlewKeys entries now unit-correct
```

### 2.6 `Panels/McduPanelHandlerWireDataRefCommand.cs` — prefix swap, drop .Replace
```csharp
static string ToUnit(string mcdu1Base, string unitToken) =>
	"AirbusFBW/" + unitToken + mcdu1Base["AirbusFBW/MCDU1".Length..];

string dataRefPath  = ToUnit(def.DataRefBase, UnitToken); // subscribe + pre-resolve
string capturedBase = def.DataRefBase;                    // composer key stays MCDU1
```
- Apply to BOTH the pre-resolve loop and the subscribe loop.
- Remove the dead `string mcdu = _isFo ? ... ;` variable.

### 2.7 `McduDisplayComposer` — NO CHANGE in Step 1
Single instance keys layers by the MCDU1-based `capturedBase`, so it is
unit-agnostic. `static _layerDefs` stays a shared read-only template.

---

## 3. External configuration for testing
`appsettings.json` → `Panels:MCDU`:
- **Captain (works today):** `ProductId = 0xBB36` (or `0` to auto-scan a lone unit).
- **First Officer test:** set `ProductId = 0xBB3E` (48958) so the FO device is
  selected and `_unit = FirstOfficer` → all paths become `MCDU2`.
- **Observer (not bench-testable now):** `ProductId = 0xBB3A` → `MCDU3` (same code
  path; validated later with the appropriate sim model).

Optional: add a `ForcedUnit` config override to force the token without matching
hardware, useful for pure dataref/command verification via logs.

---

## 4. Test / acceptance
- [ ] Captain: unchanged behaviour — display + keypresses drive MCDU1.
- [ ] FO: configure `ProductId=0xBB3E`; verify:
	  - [ ] Display subscribes to `AirbusFBW/MCDU2*` (log line count, no "not found").
	  - [ ] Keypresses fire `AirbusFBW/MCDU2*` commands (NOT MCDU1) — confirms the
			ordering-bug fix.
	  - [ ] `VertSlewKeys` reads from `AirbusFBW/MCDU2VertSlewKeys`.
- [ ] Log detected unit + effective token on connect.
- [ ] Regression: brightness/backlight/teleport recovery still work.

---

## 5. Checklist
- [ ] Add `McduUnit` enum.
- [ ] Add `WinWingMcduHidDevice.Unit`.
- [ ] Resolve `_unit` BEFORE `RegisterDataRefsAndCommands` (ordering-bug fix).
- [ ] Replace `_isFo` with `_unit`/`UnitToken` everywhere.
- [ ] Update Reg + Wire path building; remove `.Replace` and dead variable.
- [ ] Log unit/token; test Captain then FO.
- [ ] (No composer change in Step 1.)

---

## 6. Notes
- Copyright headers on new/edited files: **2026**.
- Do NOT touch `Program.cs` DI in Step 1 (still a single instance). The existing
  second `"MCDU2"` registration in `Program.cs` is left as-is for now and will be
  removed in Step 2; if it interferes with single-instance testing, temporarily
  comment it out.
