# nocscienceat.WinWingMcdu

WinWing MCDU panel driver for X-Plane, built on the `nocscienceat.XPlanePanel` / `nocscienceat.XPlaneWebConnector` framework.

Drives the WinWing MCDU hardware (Captain, First Officer, Observer) via USB HID — reads 74 key presses, renders the 14×24 color character LCD display with dual font sizes, and controls 9 LED annunciators plus backlight brightness. All display content and button commands bridge to X-Plane via the ToLiss AirbusFBW plugin datarefs and commands.

## Features

- **Full keyboard** — all 74 keys (LSK, page, numeric, alpha, special) with begin/end command pairs for hold-timing support (e.g. CLR long-press)
- **Color LCD display** — 14 lines × 24 characters, 9 colors, large/small font, per-character color from overlapping ToLiss dataref layers
- **Symbol decoding** — brackets, arrows, and box characters with per-symbol color mapping
- **Captain/FO/Observer auto-detection** — automatically selects MCDU1/MCDU2/MCDU3 datarefs based on the connected device PID
- **Multi-MCDU support** — `McduMetaPanelHandler` detects every connected MCDU and drives Captain, First Officer, and Observer units simultaneously
- **USB disconnect/reconnect** — automatic recovery with display restore from cached dataref state
- **Teleport detection** — re-initializes the display after aircraft reloads
- **Display throttling** — coalesces rapid dataref updates to prevent display controller overflow
- **Dataref pre-caching** — resolves all dataref IDs in parallel before subscribing for fast initial page display

## Installation

```bash
dotnet add package nocscienceat.WinWingMcdu
```

## Usage

### Basic Setup

```csharp
using nocscienceat.WinWingMcdu.Panels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using nocscienceat.XPlanePanel;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables("XP_");

builder.Services.AddXPlaneWebConnector(builder.Configuration);
builder.Services.AddXPlanePanel();

// Auto-detects every connected WinWing MCDU (Captain / First Officer / Observer)
// and spawns one unit-aware handler per physical device.
builder.Services.AddSingleton<IPanelHandler, McduMetaPanelHandler>();

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var host = builder.Build();
await host.RunAsync();
```

> Advanced: to drive a single, explicitly-configured MCDU without auto-detection,
> register `McduPanelHandler` directly instead of `McduMetaPanelHandler`. It accepts
> optional `panelName`, `forcePid`, and `forcedUnit` constructor arguments.

### Configuration

```json
{
  "Panels": {
    "MCDU": {
      "Enabled": true
    },
    "MCDU2": {
      "Enabled": false,
      "ProductId": 47934
    }
  }
}
```

| Setting | Type | Default | Description |
|---------|------|---------|-------------|
| `Enabled` | bool | false | Enable/disable this MCDU instance. Ignored for units detected by `McduMetaPanelHandler` (detected devices are always driven) |
| `VendorId` | int | 0x4098 (16536) | USB Vendor ID for WinWing devices |
| `ProductId` | int | 0 | USB Product ID. `0` = auto-detect. `48182` = Captain, `47934` = FO, `47930` = Observer |
| `DefaultBrightness` | int | 180 | Initial LCD/key backlight brightness (0–255) |

## Supported Devices

| Device | VID | PID | Dataref prefix |
|--------|-----|-----|----------------|
| MCDU Captain | 0x4098 | 0xBB36 (48182) | MCDU1 |
| MCDU First Officer | 0x4098 | 0xBB3E (47934) | MCDU2 |
| MCDU Observer | 0x4098 | 0xBB3A (47930) | MCDU3 |

## Architecture

- `McduMetaPanelHandler` — virtual panel that detects connected MCDU devices and spawns one unit-aware `McduPanelHandler` per device
- `McduPanelHandler` — main panel handler with lifecycle, reconnect, and display throttling
- `McduPanelHandlerRegDataRefCommand.cs` — dataref/command registration and button dispatch table
- `McduPanelHandlerWireDataRefCommand.cs` — subscription wiring, pre-caching, and teleport detection
- `McduDisplayComposer` — merges per-color ToLiss dataref layers into a single display page
- `McduPage` — 14×24 character model with dirty tracking and wire-format encoding
- `WinWingMcduHidDevice` — USB HID I/O (read loop, write channel, LED control, display protocol)

## Protocol Documentation

See [docs/MCDU-Protocol-Analysis.md](docs/MCDU-Protocol-Analysis.md) for the full USB HID protocol specification.

## License

This project is licensed under the **GNU General Public License v3.0**
(GPL-3.0). See the [LICENSE](LICENSE) file for details.

### Attribution

This project is a C# port derived from
[XSchenFly](https://github.com/schenlap/XSchenFly) by **memo5@gmx.at**,
originally released under the GPL-3.0 license. Hardware protocol derived
from reverse engineering by [memo5@gmx.at](https://github.com/schenlap/winwing_mcdu).

C# port and modifications by **Klemens Urban**
(<klemens.urban@outlook.com>, https://github.com/klemensurban).

### Dependencies

This project depends on the
[nocscienceat.XPlanePanel](https://github.com/klemensurban/nocscienceat.XPlanePanel)
framework and the
[nocscienceat.XPlaneWebConnector](https://github.com/klemensurban/nocscienceat.XPlaneWebConnector),
which are licensed separately under the **MIT License** by Klemens Urban.
