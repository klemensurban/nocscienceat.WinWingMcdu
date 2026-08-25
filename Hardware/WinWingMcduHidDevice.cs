// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// Hardware protocol definitions derived from reverse engineering by
// memo5@gmx.at (https://github.com/schenlap/winwing_mcdu)
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers;
using System.ComponentModel;
using System.Threading.Channels;
using HidSharp;
using Microsoft.Extensions.Logging;

namespace nocscienceat.WinWingMcdu.Hardware;

/// <summary>
/// Manages the USB HID connection to a WinWing MCDU device. Handles device discovery,
/// reading button states, writing LED commands, and LCD display updates.
/// Thread-safe: writes go through a channel-based single-consumer queue,
/// reads run on a dedicated task.
/// </summary>
internal sealed class WinWingMcduHidDevice : IDisposable
{
    private int _inputReportSize;
    private readonly ILogger _logger;
    private HidStream? _stream;
    private Task? _writeTask;
    private Task? _readTask;

    private readonly Channel<byte[]> _hidWriteChannel =
        Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>
    /// Fired on the HidSharp reader thread when a HID report arrives.
    /// Parameters: (byte[] report, int actualBytes).
    /// Subscribers must not block and must not retain the buffer reference.
    /// </summary>
    public event Action<byte[], int>? ReportReceived;

    /// <summary>
    /// Fired when the device is physically disconnected (IOException during read/write).
    /// The panel handler should start a reconnection loop.
    /// </summary>
    public event Action? Disconnected;

    public McduDeviceMask DeviceMask { get; private set; }
    public bool IsOpen => _stream != null;

    /// <summary>The flight-deck position (Captain/FirstOfficer/Observer) of the opened device.</summary>
    public McduUnit Unit => UnitFromMask(DeviceMask);

    /// <summary>Maps a device mask to its flight-deck MCDU unit.</summary>
    public static McduUnit UnitFromMask(McduDeviceMask mask) =>
        mask.HasFlag(McduDeviceMask.FirstOfficer) ? McduUnit.FirstOfficer :
        mask.HasFlag(McduDeviceMask.Observer)     ? McduUnit.Observer     :
                                                    McduUnit.Captain;

    /// <summary>
    /// Determines the flight-deck unit WITHOUT opening the device.
    /// If <paramref name="forcePid"/> is non-zero, its mask is looked up in
    /// <see cref="McduConstants.KnownDevices"/>; otherwise the first present known
    /// device on the USB bus is used. Defaults to <see cref="McduUnit.Captain"/>.
    /// </summary>
    public static McduUnit DetectUnit(int vid, int forcePid)
    {
        if (forcePid != 0)
        {
            var known = McduConstants.KnownDevices.FirstOrDefault(d => d.Pid == forcePid);
            return UnitFromMask(known.Mask);
        }

        foreach (var (pid, _, mask) in McduConstants.KnownDevices)
        {
            if (DeviceList.Local.GetHidDevices(vid, pid).Any())
                return UnitFromMask(mask);
        }

        return McduUnit.Captain;
    }

    public WinWingMcduHidDevice(ILogger logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Discovers and opens the first matching WinWing MCDU device.
    /// If <paramref name="forcePid"/> is non-zero, only that PID is tried.
    /// </summary>
    public bool FindAndOpen(int vid, int forcePid)
    {
        if (forcePid != 0)
        {
            var devices = DeviceList.Local.GetHidDevices(vid, forcePid);
            var device = devices.FirstOrDefault();
            if (device != null)
            {
                var known = McduConstants.KnownDevices.FirstOrDefault(d => d.Pid == forcePid);
                DeviceMask = known.Mask != 0 ? known.Mask : McduDeviceMask.Mcdu | McduDeviceMask.Captain;
                _inputReportSize = device.GetMaxInputReportLength();
                _stream = device.Open();
                _logger.LogInformation("[MCDU] Opened forced device PID 0x{Pid:X4}, input report size={ReportSize}", forcePid, _inputReportSize);
                return true;
            }
            _logger.LogWarning("[MCDU] Forced PID 0x{Pid:X4} not found", forcePid);
            return false;
        }

        foreach (var (pid, name, mask) in McduConstants.KnownDevices)
        {
            _logger.LogDebug("[MCDU] Searching for WinWing {Name} ...", name);
            var devices = DeviceList.Local.GetHidDevices(vid, pid);
            var device = devices.FirstOrDefault();
            if (device != null)
            {
                DeviceMask = mask;
                _inputReportSize = device.GetMaxInputReportLength();
                _stream = device.Open();
                _logger.LogInformation("[MCDU] Found WinWing {Name}, input report size={ReportSize}", name, _inputReportSize);
                return true;
            }
        }

        _logger.LogWarning("[MCDU] No compatible WinWing MCDU device found");
        return false;
    }

    /// <summary>Starts the background write-channel consumer and async read loop.</summary>
    public void StartIo(CancellationToken ct)
    {
        _writeTask = Task.Run(() => DrainWriteChannelAsync(ct), ct);
        _readTask = Task.Run(() => ReadLoopAsync(ct), ct);
    }

    /// <summary>Sends the 18 display initialization packets.</summary>
    public void InitDisplay()
    {
        foreach (var packet in McduConstants.DisplayInitPackets)
            _hidWriteChannel.Writer.TryWrite(packet);
    }

    /// <summary>Sends an LED brightness command.</summary>
    public void SetLed(McduLed led, byte brightness)
    {
        byte[] data = [0x02, 0x32, 0xBB, 0, 0, 3, 0x49, (byte)led, brightness, 0, 0, 0, 0, 0];
        _hidWriteChannel.Writer.TryWrite(data);
    }

    /// <summary>
    /// Writes an encoded page buffer to the display as a series of 0xF2 packets.
    /// </summary>
    public void WritePage(byte[] encodedPage)
    {
        int offset = 0;
        while (offset < encodedPage.Length)
        {
            int chunkLen = Math.Min(McduConstants.HidPayloadSize, encodedPage.Length - offset);
            var packet = new byte[McduConstants.HidPacketSize];
            packet[0] = McduConstants.DisplayDataPrefix;
            Array.Copy(encodedPage, offset, packet, 1, chunkLen);
            _hidWriteChannel.Writer.TryWrite(packet);
            offset += chunkLen;
        }
    }

    /// <summary>Clears the display to blank spaces.</summary>
    public void ClearDisplay()
    {
        // 16 blank-line packets (white space)
        for (int i = 0; i < 16; i++)
        {
            var packet = new byte[McduConstants.HidPacketSize];
            packet[0] = McduConstants.DisplayDataPrefix;
            for (int j = 0; j < 21; j++) // 21 chars fit in 63 bytes (3 bytes each)
            {
                int pos = 1 + j * 3;
                packet[pos] = 0x42;     // white color low
                packet[pos + 1] = 0x00; // white color high
                packet[pos + 2] = 0x20; // space
            }
            _hidWriteChannel.Writer.TryWrite(packet);
        }
    }

    // ========================================================================
    // Read loop
    // ========================================================================

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_stream == null) break;
            try
            {
                byte[] report = ArrayPool<byte>.Shared.Rent(_inputReportSize);
                try
                {
                    int totalBytes = await _stream.ReadAsync(report.AsMemory(0, _inputReportSize), ct);

                    if (totalBytes > 0)
                        ReportReceived?.Invoke(report, totalBytes);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(report);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (ObjectDisposedException)
            {
                _logger.LogDebug("[MCDU] HID read stopped (stream closed)");
                break;
            }
            catch (IOException ex) when (IsDeviceDisconnected(ex))
            {
                _logger.LogWarning("[MCDU] HID device disconnected: {Message}", ex.Message);
                CloseStream();
                Disconnected?.Invoke();
                break;
            }
            catch (IOException)
            {
                // Read timeout or transient I/O error — retry silently
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MCDU] HID read error");
                await Task.Delay(50, ct);
            }
        }
    }

    // ========================================================================
    // Write drain
    // ========================================================================

    private async Task DrainWriteChannelAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var packet in _hidWriteChannel.Reader.ReadAllAsync(ct))
            {
                if (_stream == null) continue;
                try
                {
                    _stream.Write(packet);
                }
                catch (ObjectDisposedException)
                {
                    _logger.LogDebug("[MCDU] HID write stopped (stream closed)");
                    break;
                }
                catch (IOException ex) when (IsDeviceDisconnected(ex))
                {
                    _logger.LogWarning("[MCDU] HID write: device disconnected");
                    CloseStream();
                    Disconnected?.Invoke();
                    break;
                }
                catch (IOException)
                {
                    // Transient write error — skip this packet
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[MCDU] HID write error");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        _hidWriteChannel.Writer.TryComplete();
        try { _writeTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { _readTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        CloseStream();
    }

    private void CloseStream()
    {
        var s = Interlocked.Exchange(ref _stream, null);
        try { s?.Close(); } catch { }
        try { s?.Dispose(); } catch { }
    }

    /// <summary>
    /// Checks if an IOException indicates the device was physically disconnected
    /// (Win32 ERROR_DEVICE_NOT_CONNECTED = 1167) vs. a read timeout.
    /// </summary>
    private static bool IsDeviceDisconnected(IOException ex)
    {
        return ex.InnerException is Win32Exception { NativeErrorCode: 1167 };
    }
}
