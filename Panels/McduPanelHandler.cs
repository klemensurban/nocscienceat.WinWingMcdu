// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using nocscienceat.WinWingMcdu.Configuration;
using nocscienceat.WinWingMcdu.Hardware;
using nocscienceat.XPlanePanel;
using nocscienceat.XPlanePanel.Services;
using nocscienceat.XPlaneWebConnector.Interfaces;

namespace nocscienceat.WinWingMcdu.Panels;

/// <summary>
/// WinWing MCDU panel handler. Communicates with the WinWing MCDU hardware
/// via USB HID. Reads key presses, drives the character LCD display and LEDs,
/// and bridges everything to X-Plane datarefs and commands via the ToLiss plugin.
/// </summary>
public partial class McduPanelHandler : PanelHandlerBase<WinWingMcduConfig>
{
    private WinWingMcduHidDevice? _hidDevice;
    private readonly McduDisplayComposer _composer = new();
    private readonly string _panelName;
    private readonly int _forcePid;
    private readonly McduUnit? _forcedUnit;
    private McduUnit _unit = McduUnit.Captain;
    private bool _baselineEstablished;
    private uint _lastButtons0, _lastButtons1, _lastButtons2;
    private bool _teleportRecoveryActive;

    [ThreadStatic] private static string? s_pendingPanelName;

    // PanelName is called by the base constructor to bind config.
    // During construction, _panelName is not yet set, so we fall back to s_pendingPanelName.
    // After construction, _panelName is set and s_pendingPanelName is cleared.
    public override string PanelName => _panelName ?? s_pendingPanelName ?? "MCDU";
    public override bool IsConnected => _hidDevice?.IsOpen ?? false;

    /// <summary>ToLiss dataref/command unit token for the active unit: "MCDU1" | "MCDU2" | "MCDU3".</summary>
    private string UnitToken => $"MCDU{(int)_unit}";

    /// <summary>
    /// Index into the <c>AirbusFBW/DUBrightness</c> float array for this unit's MCDU display.
    /// 6 = Captain MCDU, 7 = First Officer MCDU (both verified). 8 = Observer MCDU
    /// (extrapolated from the Capt/FO pattern — unverified until testable).
    /// </summary>
    private int ScreenBrightnessDuIndex => _unit switch
    {
        McduUnit.FirstOfficer => 7,
        McduUnit.Observer => 8,
        _ => 6,
    };

    public McduPanelHandler(IXPlaneWebConnector connector, IConfiguration configuration,
        ILogger<McduPanelHandler> logger, IDataRefCommandProvider? overrideProvider = null,
        string panelName = "MCDU", int forcePid = 0, McduUnit? forcedUnit = null)
        : base(connector, CapturePanelName(configuration, panelName), logger, overrideProvider)
    {
        _panelName = panelName;
        _forcePid = forcePid;
        _forcedUnit = forcedUnit;
        s_pendingPanelName = null;
    }

    /// <summary>
    /// USB Product ID to open. When the meta panel binds this handler to a specific
    /// device it passes a non-zero <c>forcePid</c>; otherwise the configured
    /// <see cref="WinWingMcduConfig.ProductId"/> (0 = auto-detect) is used.
    /// </summary>
    private int EffectiveProductId => _forcePid != 0 ? _forcePid : _config.ProductId;

    private static IConfiguration CapturePanelName(IConfiguration config, string panelName)
    {
        s_pendingPanelName = panelName;
        return config;
    }

    // =====================================================================
    // Lifecycle
    // =====================================================================

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        // Resolve the flight-deck unit BEFORE the base class runs
        // RegisterDataRefsAndCommands(), which needs the correct MCDUx token.
        // (The full device open still happens later in OnConnectedAsync.)
        _unit = _forcedUnit ?? WinWingMcduHidDevice.DetectUnit(_config.VendorId, EffectiveProductId);
        _logger.LogInformation("[MCDU] Resolved unit {Unit} — using {Token} datarefs/commands", _unit, UnitToken);

        await base.ConnectAsync(cancellationToken);
    }

    protected override async Task OnConnectedAsync(CancellationToken cancellationToken)
    {
        // 1. Open the WinWing MCDU USB HID device
        _hidDevice = new WinWingMcduHidDevice(_logger);

        if (!_hidDevice.FindAndOpen(_config.VendorId, EffectiveProductId))
        {
            _logger.LogWarning("{Panel} no compatible WinWing MCDU device found", PanelName);
            _hidDevice.Dispose();
            _hidDevice = null;
            return;
        }

        // 2. Verify the opened device matches the unit resolved at registration time.
        //    A mismatch means datarefs/commands were registered for the wrong unit.
        if (_hidDevice.Unit != _unit)
        {
            _logger.LogWarning("[MCDU] Unit mismatch: registered for {Registered} but opened device is {Opened}. " +
                "Set Panels:{Panel}:ProductId explicitly to avoid this.", _unit, _hidDevice.Unit, PanelName);
        }

        // 3. Build button dispatch table
        CreateButtonDispatchTable();

        // 4. Wire up HID report events and start I/O
        _hidDevice.ReportReceived += OnHidReport;
        _hidDevice.Disconnected += OnHidDisconnected;
        _hidDevice.StartIo(cancellationToken);

        // 5. Initialize display controller and show startup screen
        _hidDevice.InitDisplay();
        await Task.Delay(500, cancellationToken);
        await ShowStartupDiagnosticsAsync(cancellationToken);

        // 6. Wait for the ToLiss AirbusFBW plugin to confirm it is alive
        //    before subscribing to MCDU datarefs (they only exist once the aircraft is loaded)
        var tcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable handshakeSub = await _connector.SubscribeAsync(
            "xplanewebconnector/AirbusFBWalive",
            (int v) => { if (v == 1) tcs.TrySetResult(v); });

        try
        {
            await _connector.SetDataRefValueAsync("xplanewebconnector/AirbusFBWalive", 1);
            await tcs.Task.WaitAsync(cancellationToken);
            _logger.LogInformation("[MCDU] AirbusFBW alive handshake verified");
        }
        finally
        {
            handshakeSub.Dispose();
        }

        // 7. Subscribe to all X-Plane datarefs
        await SubscribeToDataRefsAsync(cancellationToken);

        _logger.LogInformation("{Panel} connected (device: {Mask})", PanelName, _hidDevice.DeviceMask);
    }

    protected override Task OnDisconnectingAsync()
    {
        if (_hidDevice is not null)
        {
            _hidDevice.ReportReceived -= OnHidReport;
            _hidDevice.Disconnected -= OnHidDisconnected;
            _hidDevice.SetLed(McduLed.Fail, 1);
        }

        _hidDevice?.Dispose();
        _hidDevice = null;
        return Task.CompletedTask;
    }

    // =====================================================================
    // USB disconnect / reconnect handling
    // =====================================================================

    private void OnHidDisconnected()
    {
        _logger.LogWarning("[MCDU] USB device disconnected — starting reconnection polling");
        _baselineEstablished = false;

        // Dispose the old device completely (stops I/O tasks, drains channel)
        var oldDevice = _hidDevice;
        _hidDevice = null;
        oldDevice?.Dispose();

        _ = Task.Run(async () =>
        {
            const int pollIntervalMs = 3000;
            const int maxRetries = 60;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                await Task.Delay(pollIntervalMs);
                try
                {
                    // Create a fresh device — clean channel, no stale packets
                    var newDevice = new WinWingMcduHidDevice(_logger);
                    if (!newDevice.FindAndOpen(_config.VendorId, EffectiveProductId))
                    {
                        newDevice.Dispose();
                        continue;
                    }

                    _logger.LogInformation("[MCDU] USB device found (attempt {Attempt}) — initializing", attempt);

                    newDevice.ReportReceived += OnHidReport;
                    newDevice.Disconnected += OnHidDisconnected;
                    newDevice.StartIo(default);

                    newDevice.InitDisplay();
                    await Task.Delay(500);
                    newDevice.SetLed(McduLed.Backlight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));
                    newDevice.SetLed(McduLed.ScreenBacklight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));

                    // Animate plane landing, then show reconnect message
                    await AnimatePlaneLandingAsync(newDevice);

                    var welcomePage = new McduPage();
                    welcomePage.Clear();
                    WriteText(welcomePage, 0, 3, "MCDU for X-Plane", McduColor.White, false);
                    WriteText(welcomePage, 1, 3, "for TOLISS Airbus", McduColor.White, false);
                    WriteText(welcomePage, 3, 1, "nocscienceat panel", McduColor.White, false);
                    WriteText(welcomePage, 8, 3, "USB reconnected", McduColor.Green, false);
                    WriteText(welcomePage, 12, 1, "github.com/klemensurban", McduColor.Amber, true);
                    newDevice.WritePage(welcomePage.Encode());
                    await Task.Delay(2000);

                    _hidDevice = newDevice;
                    _baselineEstablished = false;

                    // Force redraw from cached dataref layers
                    EnqueueWork(() =>
                    {
                        var page = _composer.Compose();
                        page.ForceDirty();
                        _hidDevice?.WritePage(page.Encode());
                    });

                    _logger.LogInformation("[MCDU] USB device re-initialized, display and buttons active");
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("[MCDU] Reconnect attempt {Attempt} failed: {Message}", attempt, ex.Message);
                }
            }

            _logger.LogError("[MCDU] Failed to reconnect after {Max} attempts — restart the application", maxRetries);
        });
    }

    // =====================================================================
    // HID report processing — button bitmask XOR edge detection
    // =====================================================================

    private void OnHidReport(byte[] data, int actualBytes)
    {
        // Skip display init ACKs (report ID 0xF0)
        if (data[0] != 0x01) return;
        if (actualBytes < 13) return;

        // Build button bitmask from bytes 1-12
        uint b0 = (uint)(data[1] | (data[2] << 8) | (data[3] << 16) | (data[4] << 24));
        uint b1 = (uint)(data[5] | (data[6] << 8) | (data[7] << 16) | (data[8] << 24));
        uint b2 = (uint)(data[9] | (data[10] << 8) | (data[11] << 16) | (data[12] << 24));

        if (!_baselineEstablished)
        {
            _lastButtons0 = b0;
            _lastButtons1 = b1;
            _lastButtons2 = b2;
            _baselineEstablished = true;
            _logger.LogInformation("[MCDU] Baseline b0=0x{B0:X8} b1=0x{B1:X8} b2=0x{B2:X8}", b0, b1, b2);
            return;
        }

        if (b0 != _lastButtons0 || b1 != _lastButtons1 || b2 != _lastButtons2)
        {
            uint c0 = b0 ^ _lastButtons0;
            uint c1 = b1 ^ _lastButtons1;
            uint c2 = b2 ^ _lastButtons2;
            var changedBits = new List<int>();
            for (int i = 0; i < 32; i++) { if ((c0 & (1u << i)) != 0) changedBits.Add(i); }
            for (int i = 0; i < 32; i++) { if ((c1 & (1u << i)) != 0) changedBits.Add(32 + i); }
            for (int i = 0; i < 32; i++) { if ((c2 & (1u << i)) != 0) changedBits.Add(64 + i); }

            _logger.LogDebug("[MCDU] Button change bits=[{Bits}]", string.Join(",", changedBits));
        }

        DispatchButtonChanges(b0, _lastButtons0, 0, 32);
        DispatchButtonChanges(b1, _lastButtons1, 32, 32);
        DispatchButtonChanges(b2, _lastButtons2, 64, Math.Min(32, McduConstants.ButtonCount - 64));

        _lastButtons0 = b0;
        _lastButtons1 = b1;
        _lastButtons2 = b2;
    }

    private void DispatchButtonChanges(uint current, uint last, int baseId, int count)
    {
        uint changed = current ^ last;
        if (changed == 0) return;

        for (int i = 0; i < count; i++)
        {
            uint mask = 1u << i;
            if ((changed & mask) == 0) continue;

            bool pressed = (current & mask) != 0;
            int buttonId = baseId + i;

            if (!_buttonMap.TryGetValue(buttonId, out var entry))
                continue;

            if (pressed)
            {
                _logger.LogDebug("[MCDU] Begin {Label}", entry.Label);
                EnqueueWork(async () =>
                {
                    if (TryGetCommand(entry.CommandKey, out var cmdPath))
                        await _connector.BeginCommandAsync(cmdPath);
                });
            }
            else
            {
                EnqueueWork(async () =>
                {
                    if (TryGetCommand(entry.CommandKey, out var cmdPath))
                        await _connector.EndCommandAsync(cmdPath);
                });
            }
        }
    }

    // =============================================================================
    // Display refresh — throttled to prevent display controller overflow.
    // we coalesce rapid dataref updates and flush at most every MinFlushIntervalMs.
    // =============================================================================

    private long _lastFlushTicks;
    private bool _flushPending;
    private const int MinFlushIntervalMs = 60; // 

    private void FlushDisplayIfDirty()
    {
        if (_hidDevice == null) return;

        long now = Environment.TickCount64;
        long elapsed = now - _lastFlushTicks;

        if (elapsed < MinFlushIntervalMs)
        {
            // Too soon — schedule a delayed flush to ensure this update isn't lost
            if (!_flushPending)
            {
                _flushPending = true;
                _ = Task.Run(async () =>
                {
                    await Task.Delay((int)(MinFlushIntervalMs - elapsed));
                    EnqueueWork(() =>
                    {
                        _flushPending = false;
                        FlushDisplayIfDirty();
                    });
                });
            }
            return;
        }

        var page = _composer.Compose();
        if (!page.IsDirty) return;

        byte[] encoded = page.Encode();
        _hidDevice.WritePage(encoded);
        _lastFlushTicks = now;
    }

    // =====================================================================
    // Startup screen
    // =====================================================================

    private async Task ShowStartupDiagnosticsAsync(CancellationToken ct)
    {
        if (_hidDevice == null) return;

        _hidDevice.SetLed(McduLed.Backlight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));
        _hidDevice.SetLed(McduLed.ScreenBacklight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));

        await AnimatePlaneLandingAsync(_hidDevice, ct);

        var page = new McduPage();
        page.Clear();
        WriteText(page, 0, 3,  "MCDU for X-Plane", McduColor.White, false);
        WriteText(page, 1, 3,  "for TOLISS Airbus", McduColor.White, false);
        WriteText(page, 3, 1,  "nocscienceat panel", McduColor.White, false);
        WriteText(page, 6, 1,  "waiting for X-Plane", McduColor.Amber, false);
        WriteText(page, 8, 1,  "github.com/klemensurban", McduColor.Cyan, false);
        WriteText(page, 11, 1, "HID protocol decoded by", McduColor.Cyan, true);
        WriteText(page, 12, 1, "github.com/schenlap", McduColor.Cyan, true);

        _hidDevice.WritePage(page.Encode());
        await Task.Delay(2000);
    }

    /// <summary>
    /// Animates an ASCII art plane approaching from the upper-left and landing centered at the bottom.
    /// </summary>
    private static async Task AnimatePlaneLandingAsync(WinWingMcduHidDevice device, CancellationToken ct = default)
    {
        string[] art =
        [
            @"         |         ",
            @"        _|_        ",
            @"     __/\_/\__     ",
            @"______( (.) )______",
            @"   (O) \___/ (O)   ",
            @"        ooo        "
        ];

        int artHeight = art.Length;
        int artWidth = art.Max(l => l.Length);
        int centeredCol = (McduConstants.CharsPerLine - artWidth) / 2 + 3;
        int totalFrames = McduConstants.PageLines - artHeight + artHeight; // -artHeight to PageLines-artHeight
        int startCol = -artWidth / 2 -3 ; // start partly off-screen left
        int flare = 0;

        for (int y = -artHeight; y <= McduConstants.PageLines - artHeight; y++)
        {
            var page = new McduPage();
            page.Clear();

            // Interpolate horizontal position: startCol → centeredCol
            int frame = y + artHeight; // 0-based frame index
            double t = (double)frame / totalFrames;
            int col = (int)(startCol + (centeredCol - startCol) * t);

            for (int i = 0; i < artHeight; i++)
            {
                int line = y + i;
                if (line < 0 || line >= McduConstants.PageLines) continue;

                McduColor color = i == artHeight - 1 ? McduColor.Amber : McduColor.White;
                // WriteText already clips characters outside 0..CharsPerLine
                WriteText(page, line, col, art[i], color, false);
            }

            device.WritePage(page.Encode());
            await Task.Delay(100 + flare, ct);
            flare += 30;
        }
        await Task.Delay(1500, ct);
    }

    private static void WriteText(McduPage page, int line, int col, string text, McduColor color, bool small)
    {
        for (int i = 0; i < text.Length; i++)
        {
            int c = col + i;
            if (c < 0) continue;
            if (c >= McduConstants.CharsPerLine) break;
            page.SetCell(line, c, text[i], color, small);
        }
    }
}
