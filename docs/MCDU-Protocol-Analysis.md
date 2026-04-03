# WinWing MCDU — Protocol Specification

Hardware protocol specification for the WinWing MCDU USB HID device.
Derived from reverse engineering by [memo5@gmx.at](https://github.com/schenlap/winwing_mcdu).

---

## 1. Device Detection

| Device | VID | PID | Dataref prefix |
|--------|-----|-----|----------------|
| MCDU Captain | 0x4098 | 0xBB36 | MCDU1 |
| MCDU First Officer | 0x4098 | 0xBB3E | MCDU2 |
| MCDU Observer | 0x4098 | 0xBB3A | MCDU1 |

When the FO device is detected, all `MCDU1` dataref and command paths are replaced with `MCDU2`.

---

## 2. HID Input — Button Reports

- **Report ID:** 0x01
- **Minimum length:** 13 bytes
- **Other report IDs** (e.g. 0xF0): display init ACKs — ignored

### Button bitmask layout

Bytes 1-12 form three 32-bit bitmask words (little-endian):

```
b0 = byte[1] | (byte[2] << 8) | (byte[3] << 16) | (byte[4] << 24)
b1 = byte[5] | (byte[6] << 8) | (byte[7] << 16) | (byte[8] << 24)
b2 = byte[9] | (byte[10] << 8) | (byte[11] << 16) | (byte[12] << 24)
```

XOR with previous state detects rising/falling edges. First report establishes the baseline.

### Button ID to Command mapping (74 buttons)

| ID | Key | Command |
|----|-----|---------|
| 0-5 | LSK1L-LSK6L | `AirbusFBW/MCDU1LSK1L` .. `LSK6L` |
| 6-11 | LSK1R-LSK6R | `AirbusFBW/MCDU1LSK1R` .. `LSK6R` |
| 12 | DIR TO | `AirbusFBW/MCDU1DirTo` |
| 13 | PROG | `AirbusFBW/MCDU1Prog` |
| 14 | PERF | `AirbusFBW/MCDU1Perf` |
| 15 | INIT | `AirbusFBW/MCDU1Init` |
| 16 | DATA | `AirbusFBW/MCDU1Data` |
| 17 | *(unused)* | -- |
| 18 | BRT | `AirbusFBW/MCDU1KeyBright` |
| 19 | FPLN | `AirbusFBW/MCDU1Fpln` |
| 20 | RAD NAV | `AirbusFBW/MCDU1RadNav` |
| 21 | FUEL | `AirbusFBW/MCDU1FuelPred` |
| 22 | SEC FPLN | `AirbusFBW/MCDU1SecFpln` |
| 23 | ATC | `AirbusFBW/MCDU1ATC` |
| 24 | MENU | `AirbusFBW/MCDU1Menu` |
| 25 | DIM | `AirbusFBW/MCDU1KeyDim` |
| 26 | AIRPORT | `AirbusFBW/MCDU1Airport` |
| 27 | ISCS | `toliss_airbus/iscs_open` |
| 28-31 | SLEW L/U/R/D | `AirbusFBW/MCDU1SlewLeft` .. `SlewDown` |
| 32-40 | 1-9 | `AirbusFBW/MCDU1Key1` .. `Key9` |
| 41 | DOT | `AirbusFBW/MCDU1KeyDecimal` |
| 42 | 0 | `AirbusFBW/MCDU1Key0` |
| 43 | +/- | `AirbusFBW/MCDU1KeyPM` |
| 44-69 | A-Z | `AirbusFBW/MCDU1KeyA` .. `KeyZ` |
| 70 | / | `AirbusFBW/MCDU1KeySlash` |
| 71 | SPACE | `AirbusFBW/MCDU1KeySpace` |
| 72 | OVFY | `AirbusFBW/MCDU1KeyOverfly` |
| 73 | CLR | `AirbusFBW/MCDU1KeyClear` |

All buttons use **begin/end command pairs** -- `BeginCommandAsync` on press, `EndCommandAsync` on release. This enables X-Plane hold-timing (e.g. CLR long-press clears entire scratchpad).

---

## 3. HID Output — LED Control

### Packet format (14 bytes)

```
[0x02, 0x32, 0xBB, 0x00, 0x00, 0x03, 0x49, <led_id>, <brightness>, 0, 0, 0, 0, 0]
```

### LED IDs

| ID | Name | Range | Description |
|----|------|-------|-------------|
| 0 | BACKLIGHT | 0-255 | Key backlight intensity |
| 1 | SCREEN_BACKLIGHT | 0-255 | LCD screen backlight |
| 8 | FAIL | 0/1 | FAIL annunciator |
| 9 | FM | 0/1 | FM annunciator |
| 10 | MCDU | 0/1 | MCDU annunciator |
| 11 | MENU | 0/1 | MENU annunciator |
| 12 | FM1 | 0/1 | FM1 annunciator |
| 13 | IND | 0/1 | IND annunciator |
| 14 | RDY | 0/1 | RDY annunciator |
| 15 | STATUS | 0/1 | STATUS annunciator |
| 16 | FM2 | 0/1 | FM2 annunciator |

### Brightness source datarefs

| LED | Dataref | Type | Notes |
|-----|---------|------|-------|
| SCREEN_BACKLIGHT | `AirbusFBW/DUBrightness[6]` | float 0.0-1.0 | Scaled to 0-255 |
| BACKLIGHT | `ckpt/fped/lights/mainPedLeft/anim` | float 0-270 | Clamped to 0-255 |

---

## 4. HID Output — Display Protocol

### 4.1 Display initialization

17 packets with `0xF0` prefix configure the display controller (color palette, font tables, render modes). Sent verbatim on device open. Each packet is 64 bytes:

- Byte 0: `0xF0`
- Bytes 1-2: Sequence number (`0x00 0x01` through `0x00 0x11`)
- Byte 3: Length indicator
- Remaining: Display controller configuration data

A 500ms delay after sending allows the controller to process all init packets.

### 4.2 Color palette (BGRA format in init packets)

The init packets program a color lookup table. Each palette entry is 4 bytes in **BGRA** format:

| Palette | Color | BGRA | Wire value (large) | + Small font (0x016B) |
|---------|-------|------|--------------------|-----------------------|
| 0 (0x04) | Black | 00,00,00,FF | 0x0000 | 0x016B |
| 1 (0x05) | Amber | 00,A5,FF,FF | 0x0021 | 0x018C |
| 2 (0x06) | White | FF,FF,FF,FF | 0x0042 | 0x01AD |
| 3 (0x07) | Cyan | FF,E0,00,FF | 0x0063 | 0x01CE |
| 4 (0x08) | Green | 3D,FF,00,FF | 0x0084 | 0x01EF |
| 5 (0x09) | Magenta | FF,63,FF,FF | 0x00A5 | 0x0210 |
| 6 (0x0A) | Red | -- | 0x00C6 | 0x0231 |
| 7 (0x0B) | Yellow | -- | 0x00E7 | 0x0252 |
| 8 (0x0C) | Grey | -- | 0x0108 | 0x0273 |

Wire values are palette indices spaced 0x21 apart. Small font adds offset 0x016B.

> **Note:** Cyan green component shifted from original 0xFF to 0xE0 for better visual distinction from white on the hardware LCD.

### 4.3 Character encoding

Each character on the wire is 3 bytes: `[color_low, color_high, char_byte]`

Where `color_low, color_high` is the palette wire value (little-endian), and `char_byte` is:

| Input char | Wire bytes | Display glyph |
|------------|-----------|---------------|
| `#` | `0xE2 0x98 0x90` | box |
| `<` | `0xE2 0x86 0x90` | left arrow |
| `>` | `0xE2 0x86 0x92` | right arrow |
| backtick | `0xC2 0xB0` | degree symbol |
| Line 13, col 22 | `0xE2 0x86 0x91` | up arrow (conditional) |
| Line 13, col 23 | `0xE2 0x86 0x93` | down arrow (conditional) |
| All others | Single ASCII byte | Direct |

Scratchpad arrows (cols 22-23) are conditional on `AirbusFBW/MCDU1VertSlewKeys`:
- 0: no arrows
- 1: both up + down
- 2: up only
- 3: down only

### 4.4 Page transmission

A full page (14 lines x 24 chars x 3 bytes = 1008 bytes) is chunked into 64-byte HID packets:

```
for each 63-byte chunk of encoded page:
    packet[0] = 0xF2
    packet[1..63] = chunk data
    write 64-byte USB packet
```

### 4.5 Display throttling

The display controller can be overwhelmed by rapid page writes, causing it to lock up (requires USB disconnect to recover). A minimum interval of 30ms between writes prevents this. Rapid dataref updates are coalesced -- a delayed flush ensures no update is lost.

---

## 5. ToLiss Dataref Model

### 5.1 Display layers

The MCDU display is composed from overlapping per-color dataref layers. Each dataref is a `data` (byte array) type delivering all 24 character positions at once. Non-zero, non-space characters overlay earlier layers.

#### Title (line 0)

| Dataref | Color | Font |
|---------|-------|------|
| `AirbusFBW/MCDU1titleg` | Green | Large |
| `AirbusFBW/MCDU1titles` | Symbol | Large |
| `AirbusFBW/MCDU1titlew` | White | Large |
| `AirbusFBW/MCDU1titley` | Yellow | Large |
| `AirbusFBW/MCDU1titleb` | Cyan | Large |
| `AirbusFBW/MCDU1stitley` | Yellow | Small |
| `AirbusFBW/MCDU1stitlew` | White | Small |
| `AirbusFBW/MCDU1stitleg` | Green | Small |
| `AirbusFBW/MCDU1stitleb` | Cyan | Small |

#### Labels (lines 1, 3, 5, 7, 9, 11)

For label N (1-6), display line = N x 2 - 1:

| Pattern | Colors | Font |
|---------|--------|------|
| `MCDU1label{N}{c}` | w, a, g, b, y, m, s | Small |
| `MCDU1label{N}L{c}` | g, w | Large |

#### Content (lines 2, 4, 6, 8, 10, 12)

For content N (1-6), display line = N x 2:

| Pattern | Colors | Font |
|---------|--------|------|
| `MCDU1cont{N}{c}` | b, m, a, w, g, s, y | Large |
| `MCDU1scont{N}{c}` | m, a, g, b, w, y, s | Small |

#### Scratchpad (line 13)

| Dataref | Color |
|---------|-------|
| `AirbusFBW/MCDU1spw` | White |
| `AirbusFBW/MCDU1spa` | Amber |

White takes priority: if `spw[i] != 0` then white; else if `spa[i] != 0` then amber. Trailing zeros are trimmed (workaround for buggy ToLiss data).

### 5.2 Symbol layer decoding

The `s` (symbol) layer encodes special characters with per-symbol colors:

| Byte value | Character | Color |
|------------|-----------|-------|
| `A` (0x41) | `[` | Cyan |
| `B` (0x42) | `]` | Cyan |
| `0` (0x30) | `<` | Cyan |
| `1` (0x31) | `>` | Cyan |
| `2` (0x32) | `<` | White |
| `3` (0x33) | `>` | White |
| `4` (0x34) | `<` | Amber |
| `5` (0x35) | `>` | Amber |
| `E` (0x45) | `#` | Amber |
| Other | Passthrough | Magenta |

### 5.3 Total subscription count

Using `data`-type datarefs (each delivers 24 bytes at once), the total is approximately **103 subscriptions** -- not the ~2,500 that per-index subscriptions would require.

### 5.4 Other datarefs

| Dataref | Type | Description |
|---------|------|-------------|
| `AirbusFBW/MCDU1VertSlewKeys` | int | Arrow display control (0/1/2/3) |
| `AirbusFBW/DUBrightness[6]` | float | Screen brightness (0.0-1.0) |
| `ckpt/fped/lights/mainPedLeft/anim` | float | Key backlight (0-270) |

---

## 6. Startup & Recovery

### 6.1 Startup sequence

1. Open USB HID device (auto-detect or forced PID)
2. Wire up HID report events and start I/O tasks
3. Send 17 display init packets + 500ms delay
4. Show welcome screen (LEDs + branded page)
5. Wait for `xplanewebconnector/AirbusFBWalive` handshake
6. Pre-resolve all dataref IDs in parallel (cache warm-up)
7. Subscribe to all display datarefs, brightness, and VertSlewKeys
8. Pre-resolve all command IDs in parallel

### 6.2 USB disconnect recovery

On `IOException` during HID read/write:
1. Close the stream and fire `Disconnected` event
2. Dispose the old device (stops I/O tasks, drains write channel)
3. Poll every 3 seconds for the device to reappear
4. Create a fresh `WinWingMcduHidDevice` (clean channel, no stale packets)
5. Init display, set LEDs, show welcome screen, start I/O
6. Force redraw from cached dataref layers

### 6.3 Teleport recovery

On `xplanewebconnector/teleport` level >= 2:
1. Wait 500ms for aircraft state to stabilize
2. Re-verify `AirbusFBWalive` handshake (30s timeout)
3. Reset HID: re-init display, restore LED brightness

---

## 7. Open Questions

1. **Annunciator datarefs** -- The LED hardware supports 9 annunciators (FAIL, FM, MCDU, MENU, FM1, IND, RDY, STATUS, FM2). The ToLiss datarefs that drive these are not yet identified.
2. **14-byte input packets** -- Reports with IDs other than 0x01 are received but ignored. Their purpose is unknown (possibly LED/display ACKs).
3. **Additional symbol codes** -- Only symbol bytes A, B, 0-5, and E have been observed. Others may exist.
