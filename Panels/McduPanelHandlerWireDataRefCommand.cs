// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Extensions.Logging;
using nocscienceat.WinWingMcdu.Hardware;

namespace nocscienceat.WinWingMcdu.Panels;

public partial class McduPanelHandler
{
    /// <summary>
    /// Builds the full ToLiss dataref path for a layer on the active unit.
    /// e.g. suffix "titleg" → "AirbusFBW/MCDU1titleg" (Captain) / "AirbusFBW/MCDU2titleg" (FO).
    /// </summary>
    private string ToUnitPath(string suffix) => $"AirbusFBW/{UnitToken}{suffix}";

    /// <summary>
    /// Subscribes to all MCDU-related datarefs and sets up teleport detection.
    /// Display datarefs are built programmatically from <see cref="McduDisplayComposer.LayerDefinitions"/>.
    /// </summary>
    private async Task SubscribeToDataRefsAsync(CancellationToken cancellationToken)
    {
        // ========================================================================
        // CACHE WARM-UP
        // This avoids serial HTTP round-trips during subscription, which cause
        // the visible "line by line" drawing effect on the first page.
        // ========================================================================

        var preResolveTasks = new List<Task>();
        foreach (var def in McduDisplayComposer.LayerDefinitions)
        {
            string dataRefPath = ToUnitPath(def.Suffix);
            preResolveTasks.Add(_connector.PreResolveDataRefAsync(dataRefPath));
        }
        // Also pre-resolve scalar datarefs
        preResolveTasks.Add(_connector.PreResolveDataRefAsync(GetDataRefPath("VertSlewKeys")));
        preResolveTasks.Add(_connector.PreResolveDataRefAsync(GetDataRefPath("ScreenBrightness") + $"[{ScreenBrightnessDuIndex}]"));
        preResolveTasks.Add(_connector.PreResolveDataRefAsync(GetDataRefPath("KeyBacklight")));

        await Task.WhenAll(preResolveTasks);
        _logger.LogInformation("[MCDU] Pre-resolved {Count} dataref IDs", preResolveTasks.Count);

        // ========================================================================
        // DISPLAY LAYERS — subscribe to each per-color dataref as data/string.
        // ToLiss MCDU datarefs are byte-array (data) type, not int arrays.
        // Each subscription receives all 24 character bytes at once.
        // ========================================================================

        int displaySubCount = 0;
        int displaySubFailed = 0;
        foreach (var def in McduDisplayComposer.LayerDefinitions)
        {
            // Map the unit-relative suffix to the active unit's dataref path.
            string dataRefPath = ToUnitPath(def.Suffix);

            string capturedKey = def.Suffix; // unit-relative composer key

            try
            {
                await _connector.SubscribeAsync(dataRefPath,
                    (string value) => EnqueueWork(() =>
                    {
                        byte[] bytes = System.Text.Encoding.Latin1.GetBytes(value);
                        _composer.UpdateLine(capturedKey, bytes);
                        FlushDisplayIfDirty();
                    }));

                displaySubCount++;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                displaySubFailed++;
                _logger.LogInformation("[MCDU] DataRef not found (aircraft not loaded?): {Path}", dataRefPath);
            }
        }

        _logger.LogInformation("[MCDU] Subscribed to {Count} display datarefs ({Failed} not found)",
            displaySubCount, displaySubFailed);

        if (displaySubFailed > 0)
            _logger.LogWarning("[MCDU] {Failed} display datarefs not found — ToLiss aircraft may not be loaded yet. Restart after loading.", displaySubFailed);

        // ========================================================================
        // VERT SLEW KEYS
        // ========================================================================

        try
        {
            await SubscribeEnqueuedAsync(GetDataRefPath("VertSlewKeys"), (int value) =>
            {
                _composer.SetVertSlewKeys(value);
                FlushDisplayIfDirty();
            });
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogWarning("[MCDU] VertSlewKeys dataref not found — skipping");
        }

        // ========================================================================
        // BRIGHTNESS — screen and key backlight
        // ========================================================================

        try
        {
            await _connector.SubscribeAsync(GetDataRefPath("ScreenBrightness") + $"[{ScreenBrightnessDuIndex}]",
                (float value) => EnqueueWork(() =>
                {
                    byte brightness = (byte)Math.Clamp((int)(value * 255f), 0, 255);
                    _hidDevice?.SetLed(McduLed.ScreenBacklight, brightness);
                }));
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogWarning("[MCDU] ScreenBrightness dataref not found — skipping");
        }

        try
        {
            await SubscribeEnqueuedAsync(GetDataRefPath("KeyBacklight"), (float value) =>
            {
                byte brightness = (byte)Math.Clamp((int)value, 0, 255);
                _hidDevice?.SetLed(McduLed.Backlight, brightness);
            });
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogWarning("[MCDU] KeyBacklight dataref not found — skipping");
        }

        // ========================================================================
        // COMMAND CACHE WARM-UP — pre-resolve all command IDs
        // ========================================================================

        var warmUpTasks = new List<Task>();
        foreach (var entry in _buttonMap.Values)
        {
            if (TryGetCommand(entry.CommandKey, out var cmdPath))
                warmUpTasks.Add(_connector.PreResolveCommandAsync(cmdPath));
        }
        await Task.WhenAll(warmUpTasks);
        _logger.LogInformation("[MCDU] Pre-resolved {Count} command IDs", warmUpTasks.Count);

        // ========================================================================
        // TELEPORT DETECTION
        // ========================================================================

        await SubscribeEnqueuedAsync("xplanewebconnector/teleport", (int level) =>
        {
            _logger.LogInformation("[MCDU] Teleport detected (level={Level})", level);
            if (level >= 2 && !_teleportRecoveryActive)
            {
                _teleportRecoveryActive = true;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(500, cancellationToken);
                        EnqueueWork(async () =>
                        {
                            try { await HandleTeleportAsync(cancellationToken); }
                            finally { _teleportRecoveryActive = false; }
                        });
                    }
                    catch (OperationCanceledException) { }
                }, cancellationToken);
            }
        });
    }

    /// <summary>
    /// Handles teleport recovery: waits for AirbusFBW alive, then resets HID device.
    /// </summary>
    private async Task HandleTeleportAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("[MCDU] Teleport recovery — waiting for AirbusFBW alive");

        var tcs = new TaskCompletionSource<int>();
        using var sub = await _connector.SubscribeAsync("xplanewebconnector/AirbusFBWalive",
            (int v) => { if (v == 1) tcs.TrySetResult(v); });

        await _connector.SetDataRefValueAsync("xplanewebconnector/AirbusFBWalive", 1);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await tcs.Task.WaitAsync(cts.Token);
            _logger.LogInformation("[MCDU] AirbusFBW alive confirmed — resetting HID device");
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("[MCDU] AirbusFBW alive timeout — proceeding anyway");
        }

        // Reset HID: re-init display and re-establish baseline
        _baselineEstablished = false;
        _hidDevice?.InitDisplay();
        _hidDevice?.SetLed(McduLed.Backlight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));
        _hidDevice?.SetLed(McduLed.ScreenBacklight, (byte)Math.Clamp(_config.DefaultBrightness, 0, 255));

        _logger.LogInformation("[MCDU] Teleport recovery complete");
    }
}
