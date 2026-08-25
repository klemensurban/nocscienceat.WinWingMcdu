// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

using HidSharp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using nocscienceat.WinWingMcdu.Configuration;
using nocscienceat.WinWingMcdu.Hardware;
using nocscienceat.XPlanePanel;
using nocscienceat.XPlanePanel.Services;
using nocscienceat.XPlaneWebConnector.Interfaces;

namespace nocscienceat.WinWingMcdu.Panels;

/// <summary>
/// Virtual "meta" MCDU panel. Detects every connected WinWing MCDU device at
/// connect time and spawns one unit-aware <see cref="McduPanelHandler"/> per
/// physical device, binding each child to a specific USB Product ID and
/// <see cref="McduUnit"/>. This replaces registering multiple standalone
/// <see cref="McduPanelHandler"/> instances that would otherwise race for the
/// same auto-detected device.
/// </summary>
public sealed class McduMetaPanelHandler : IPanelHandler
{
    private readonly IXPlaneWebConnector _connector;
    private readonly IConfiguration _configuration;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IDataRefCommandProvider? _overrideProvider;
    private readonly ILogger<McduMetaPanelHandler> _logger;
    private readonly WinWingMcduConfig _config;
    private readonly List<McduPanelHandler> _children = new();

    public McduMetaPanelHandler(IXPlaneWebConnector connector, IConfiguration configuration,
        ILoggerFactory loggerFactory, IDataRefCommandProvider? overrideProvider = null)
    {
        _connector = connector;
        _configuration = configuration;
        _loggerFactory = loggerFactory;
        _overrideProvider = overrideProvider;
        _logger = loggerFactory.CreateLogger<McduMetaPanelHandler>();
        _config = configuration.GetSection("Panels:MCDU").Get<WinWingMcduConfig>() ?? new WinWingMcduConfig();
    }

    /// <inheritdoc/>
    public string PanelName => "MCDU";

    /// <inheritdoc/>
    public bool IsConnected => _children.Any(c => c.IsConnected);

    /// <inheritdoc/>
    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        int vid = _config.VendorId;

        foreach (var (pid, name, mask) in McduConstants.KnownDevices)
        {
            bool present = DeviceList.Local.GetHidDevices(vid, pid).Any();
            if (!present)
            {
                continue;
            }

            McduUnit unit = WinWingMcduHidDevice.UnitFromMask(mask);
            string panelName = PanelNameForUnit(unit);

            _logger.LogInformation("[MCDU] Detected {Name} (PID 0x{Pid:X4}) \u2014 spawning child '{Panel}' as {Unit}",
                name, pid, panelName, unit);

            var childLogger = _loggerFactory.CreateLogger<McduPanelHandler>();
            var childConfiguration = BuildChildConfiguration(panelName);
            var child = new McduPanelHandler(_connector, childConfiguration, childLogger,
                _overrideProvider, panelName, forcePid: pid, forcedUnit: unit);
            _children.Add(child);
        }

        if (_children.Count == 0)
        {
            _logger.LogWarning("[MCDU] No WinWing MCDU devices detected \u2014 meta panel idle");
            return;
        }

        await Task.WhenAll(_children.Select(c => c.ConnectAsync(cancellationToken)));
    }

    /// <inheritdoc/>
    public async Task DisconnectAsync()
    {
        await Task.WhenAll(_children.Select(c => c.DisconnectAsync()));
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        foreach (var child in _children)
        {
            await child.DisposeAsync();
        }

        _children.Clear();
    }

    /// <summary>Maps a flight-deck unit to its configuration/PanelName key.</summary>
    private static string PanelNameForUnit(McduUnit unit) => unit switch
    {
        McduUnit.FirstOfficer => "MCDU2",
        McduUnit.Observer => "MCDU3",
        _ => "MCDU",
    };

    /// <summary>
    /// Builds the configuration passed to a child handler. The meta panel is the
    /// authority on device presence, so it forces <c>Panels:{panelName}:Enabled = true</c>
    /// for the detected unit while leaving all other settings (brightness, product id,
    /// dataref overrides, ...) intact via layering over the root configuration.
    /// </summary>
    private IConfiguration BuildChildConfiguration(string panelName)
    {
        return new ConfigurationBuilder()
            .AddConfiguration(_configuration)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Panels:{panelName}:Enabled"] = "true",
            })
            .Build();
    }
}
